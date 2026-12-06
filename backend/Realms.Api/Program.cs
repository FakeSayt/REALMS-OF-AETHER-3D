using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;
using Realms.Infrastructure;
using Realms.Infrastructure.Authentication;
using Realms.Infrastructure.Characters;
using Realms.Infrastructure.Economy;
using Realms.Infrastructure.Research;
using Realms.Infrastructure.Military;
using Realms.Infrastructure.World;
using Realms.Infrastructure.Administration;
using Realms.Infrastructure.Chat;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddRealmsInfrastructure(builder.Configuration);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("chat", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromSeconds(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

var app = builder.Build();

using (var bootstrapScope = app.Services.CreateScope())
{
    var bootstrapper = bootstrapScope.ServiceProvider.GetRequiredService<AdminBootstrapper>();
    await bootstrapper.InitializeAsync(
        builder.Configuration["ADMIN_BOOTSTRAP_EMAIL"],
        builder.Configuration["ADMIN_BOOTSTRAP_PASSWORD"]);
}

app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseMiddleware<SessionAuthenticationMiddleware>();

app.Use(async (context, next) =>
{
    var requestPath = context.Request.Path;
    if (requestPath.StartsWithSegments("/api/v1")
        && !requestPath.StartsWithSegments("/api/v1/admin")
        && !requestPath.StartsWithSegments("/api/v1/auth/login")
        && !requestPath.StartsWithSegments("/api/v1/auth/logout"))
    {
        var admins = context.RequestServices.GetRequiredService<AdminService>();
        var maintenance = await admins.GetMaintenanceStateAsync(context.RequestAborted);
        if (maintenance.Enabled)
        {
            var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
            var isPrivileged = account is not null
                && (await admins.HasRoleAsync(account.AccountId, "owner", context.RequestAborted)
                    || await admins.HasRoleAsync(account.AccountId, "administrator", context.RequestAborted));
            if (!isPrivileged)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers["Retry-After"] = "60";
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "maintenance_mode",
                    message = maintenance.Message,
                    retryAfterSeconds = 60
                }, context.RequestAborted);
                return;
            }
        }
    }

    await next();
});


app.MapGet("/", () => Results.Ok(new
{
    name = "REALMS OF AETHER 3D API",
    version = "0.2.0",
    status = "starting"
}));

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "realms-api",
    utc = DateTimeOffset.UtcNow
}))
.WithName("HealthCheck")
.WithTags("System");

app.MapGet("/health/ready", async (NpgsqlDataSource dataSource, CancellationToken cancellationToken) =>
{
    try
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return Results.Ok(new { status = "ready", database = "connected" });
    }
    catch (NpgsqlException)
    {
        return Results.Problem(
            title: "Database unavailable",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
})
.WithName("ReadinessCheck")
.WithTags("System");

var auth = app.MapGroup("/api/v1/auth").WithTags("Authentication");

auth.MapPost("/register", async (
    RegisterRequest request,
    AccountAuthenticationService authentication,
    CancellationToken cancellationToken) =>
{
    try
    {
        var session = await authentication.RegisterAsync(
            request.Email, request.Password, cancellationToken);

        return Results.Created("/api/v1/account/me", new AuthResponse(
            session.AccountId, session.Email, session.AccessToken, session.ExpiresAt));
    }
    catch (AuthRequestException exception)
    {
        return Results.BadRequest(new { error = exception.Code, message = exception.Message });
    }
}).RequireRateLimiting("auth");

auth.MapPost("/login", async (
    LoginRequest request,
    AccountAuthenticationService authentication,
    CancellationToken cancellationToken) =>
{
    try
    {
        var session = await authentication.LoginAsync(
            request.Email, request.Password, cancellationToken);

        return Results.Ok(new AuthResponse(
            session.AccountId, session.Email, session.AccessToken, session.ExpiresAt));
    }
    catch (AuthRequestException exception)
    {
        return Results.Json(
            new { error = exception.Code, message = exception.Message },
            statusCode: StatusCodes.Status401Unauthorized);
    }
}).RequireRateLimiting("auth");

auth.MapPost("/logout", async (
    HttpContext context,
    AccountAuthenticationService authentication,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    var authorization = context.Request.Headers["Authorization"].ToString();
    var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        ? authorization["Bearer ".Length..].Trim()
        : string.Empty;

    if (account is null || token.Length == 0)
        return Results.Unauthorized();

    await authentication.RevokeSessionAsync(token, account.AccountId, cancellationToken);
    return Results.NoContent();
}).RequireRateLimiting("auth");

app.MapGet("/api/v1/account/me", (HttpContext context) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    return account is null
        ? Results.Unauthorized()
        : Results.Ok(new { accountId = account.AccountId, email = account.Email });
})
.WithTags("Account");


app.MapGet("/api/v1/realms", async (
    CharacterService characters,
    CancellationToken cancellationToken) =>
    Results.Ok(await characters.GetOpenRealmsAsync(cancellationToken)))
.WithTags("Realms");

var characterRoutes = app.MapGroup("/api/v1/characters").WithTags("Characters");

characterRoutes.MapGet("/", async (
    HttpContext context,
    CharacterService characters,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null)
        return Results.Unauthorized();

    return Results.Ok(await characters.GetCharactersAsync(account.AccountId, cancellationToken));
});

characterRoutes.MapPost("/", async (
    CreateCharacterRequest request,
    HttpContext context,
    CharacterService characters,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null)
        return Results.Unauthorized();

    try
    {
        var character = await characters.CreateCharacterAsync(
            account.AccountId, request.RealmSlug, request.Nickname, cancellationToken);
        return Results.Created($"/api/v1/characters/{character.Id}", character);
    }
    catch (CharacterRequestException exception)
    {
        return Results.BadRequest(new { error = exception.Code, message = exception.Message });
    }
});

characterRoutes.MapPost("/{characterId:guid}/select", async (
    Guid characterId,
    HttpContext context,
    CharacterService characters,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null)
        return Results.Unauthorized();

    var selected = await characters.SelectCharacterAsync(
        account.AccountId, characterId, cancellationToken);
    return selected
        ? Results.NoContent()
        : Results.NotFound(new { error = "character_not_found" });
});

var castleRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/castle")
    .WithTags("Castle");

castleRoutes.MapGet("/", async (
    Guid characterId,
    HttpContext context,
    CastleEconomyService economy,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null)
        return Results.Unauthorized();

    var state = await economy.GetStateAsync(account.AccountId, characterId, cancellationToken);
    return state is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(state);
});

castleRoutes.MapPost("/buildings/{buildingId}/upgrade", async (
    Guid characterId,
    string buildingId,
    StartBuildingUpgradeRequest request,
    HttpContext context,
    CastleEconomyService economy,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null)
        return Results.Unauthorized();

    try
    {
        var result = await economy.StartUpgradeAsync(account.AccountId, characterId,
            buildingId, request.IdempotencyKey, cancellationToken);
        return Results.Ok(result);
    }
    catch (EconomyRequestException exception)
    {
        var status = exception.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : exception.Code == "insufficient_resources" || exception.Code == "construction_queues_full"
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});


var researchRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/research").WithTags("Academy Research");

researchRoutes.MapGet("/", async (
    Guid characterId, HttpContext context, AcademyResearchService research,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var state = await research.GetStateAsync(account.AccountId, characterId, cancellationToken);
    return state is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(state);
});

researchRoutes.MapPost("/{researchId}/start", async (
    Guid characterId, string researchId, StartResearchRequest request,
    HttpContext context, AcademyResearchService research, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await research.StartAsync(account.AccountId, characterId,
            researchId, request.IdempotencyKey, cancellationToken));
    }
    catch (ResearchRequestException exception)
    {
        var status = exception.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "research_queue_full" or "insufficient_resources" or "academy_requirement"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});


var immortalRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/immortals")
    .WithTags("Immortals");

immortalRoutes.MapPost("/{immortalId:guid}/skills/{skillId}/upgrade", async (
    Guid characterId, Guid immortalId, string skillId, UpgradeImmortalSkillRequest request,
    HttpContext context, ImmortalSkillUpgradeService upgrades, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await upgrades.UpgradeSkillAsync(account.AccountId, characterId,
            immortalId, skillId, request.IdempotencyKey, cancellationToken));
    }
    catch (ImmortalProgressionRequestException exception)
    {
        var status = exception.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "insufficient_gold" or "immortal_level_requirement"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

immortalRoutes.MapGet("/", async (
    Guid characterId, HttpContext context, ImmortalProgressionService immortals,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var roster = await immortals.GetRosterAsync(account.AccountId, characterId, cancellationToken);
    return roster is null
        ? Results.NotFound(new { error = "character_not_found" })
        : Results.Ok(roster);
});

var trainingRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/training").WithTags("Troop Training");

trainingRoutes.MapGet("/", async (
    Guid characterId, HttpContext context, TroopTrainingService training,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var state = await training.GetStateAsync(account.AccountId, characterId, cancellationToken);
    return state is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(state);
});

trainingRoutes.MapPost("/start", async (
    Guid characterId, StartTroopTrainingRequest request, HttpContext context,
    TroopTrainingService training, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await training.StartAsync(account.AccountId, characterId,
            request.TroopId, request.Quantity, request.IdempotencyKey, cancellationToken));
    }
    catch (TrainingRequestException exception)
    {
        var status = exception.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "training_queue_full" or "insufficient_resources" or "barracks_requirement"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});


trainingRoutes.MapPut("/allocations", async (
    Guid characterId, SetTroopAllocationRequest request, HttpContext context,
    TroopAllocationService allocations, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await allocations.SetAsync(account.AccountId, characterId,
            request.TroopId, request.AssignmentType, request.AssignmentId,
            request.Quantity, cancellationToken));
    }
    catch (TroopAllocationRequestException exception)
    {
        var status = exception.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "insufficient_unassigned_troops" or "invalid_assignment"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});


var hospitalRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/hospital").WithTags("Hospital");

hospitalRoutes.MapGet("/", async (
    Guid characterId, HttpContext context, HospitalService hospital,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var state = await hospital.GetStateAsync(account.AccountId, characterId, cancellationToken);
    return state is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(state);
});

hospitalRoutes.MapPost("/heal", async (
    Guid characterId, StartHealingRequest request, HttpContext context,
    HospitalService hospital, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await hospital.StartAsync(account.AccountId, characterId,
            request.TroopId, request.Quantity, request.IdempotencyKey, cancellationToken));
    }
    catch (HospitalRequestException exception)
    {
        var status = exception.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "healing_queue_full" or "insufficient_resources"
                or "insufficient_wounded" or "hospital_capacity" or "hospital_unavailable"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

var worldRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/world").WithTags("World Map and Marches");

worldRoutes.MapGet("/marches", async (
    Guid characterId, HttpContext context, WorldMapService world,
    CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var marches = await world.GetMarchesAsync(account.AccountId, characterId, cancellationToken);
    return marches is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(marches);
});

worldRoutes.MapGet("/", async (
    Guid characterId, HttpContext context, WorldMapService world,
    int? radius, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        var map = await world.GetMapAsync(account.AccountId, characterId, radius ?? 12, cancellationToken);
        return map is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(map);
    }
    catch (WorldMapRequestException exception)
    {
        return Results.BadRequest(new { error = exception.Code, message = exception.Message });
    }
});

worldRoutes.MapPost("/marches/{marchId:guid}/dispatch", async (
    Guid characterId, Guid marchId, DispatchMarchRequest request,
    HttpContext context, WorldMapService world, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        var journey = await world.DispatchAsync(account.AccountId, characterId, marchId,
            request.TargetObjectId, request.Mission, request.IdempotencyKey, cancellationToken);
        return Results.Ok(journey);
    }
    catch (WorldMapRequestException exception)
    {
        var status = exception.Code == "character_not_found" || exception.Code == "march_not_found"
            || exception.Code == "target_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "march_busy" or "different_realm" or "incomplete_formation" or "invalid_target"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

worldRoutes.MapPost("/marches/{marchId:guid}/gather", async (
    Guid characterId, Guid marchId, HttpContext context,
    WorldMapService world, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await world.GatherAsync(account.AccountId, characterId, marchId, cancellationToken));
    }
    catch (WorldMapRequestException exception)
    {
        var status = exception.Code is "gather_journey_not_ready" or "resource_node_depleted"
            ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

worldRoutes.MapGet("/marches/{marchId:guid}", async (
    Guid characterId, Guid marchId, HttpContext context,
    WorldMapService world, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var journey = await world.ProcessJourneyAsync(account.AccountId, characterId, marchId, cancellationToken);
    return journey is null ? Results.NotFound(new { error = "journey_not_found" }) : Results.Ok(journey);
});

worldRoutes.MapPost("/marches/{marchId:guid}/return", async (
    Guid characterId, Guid marchId, HttpContext context,
    WorldMapService world, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await world.ReturnAsync(account.AccountId, characterId, marchId, cancellationToken));
    }
    catch (WorldMapRequestException exception)
    {
        var status = exception.Code == "journey_not_found" ? StatusCodes.Status404NotFound
            : exception.Code is "not_at_target" or "journey_state_changed" or "march_state_changed"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

var battleRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/battles").WithTags("Battle Reports");

battleRoutes.MapPost("/resolve", async (
    Guid characterId, ResolveMarchBattleRequest request, HttpContext context,
    MarchBattleService battles, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        var reportId = await battles.ResolveAsync(account.AccountId, characterId,
            request.AttackerMarchId, request.DefenderCharacterId, request.DefenderMarchId,
            request.IdempotencyKey, cancellationToken);
        return Results.Ok(new { reportId });
    }
    catch (MarchBattleRequestException exception)
    {
        var status = exception.Code.EndsWith("_not_found", StringComparison.Ordinal)
            ? StatusCodes.Status404NotFound
            : exception.Code is "different_realm" or "incomplete_formation" or "invalid_formation" or "marches_not_co_located"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

battleRoutes.MapPost("/resolve-monster", async (
    Guid characterId, ResolveMonsterBattleRequest request, HttpContext context,
    MarchBattleService battles, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        var reportId = await battles.ResolveMonsterAsync(account.AccountId, characterId,
            request.AttackerMarchId, request.MonsterObjectId,
            request.IdempotencyKey, cancellationToken);
        return Results.Ok(new { reportId });
    }
    catch (MarchBattleRequestException exception)
    {
        var status = exception.Code is "attacker_march_not_found" or "monster_not_found"
            ? StatusCodes.Status404NotFound
            : exception.Code is "invalid_monster_target" or "idempotency_key_reused" or "journey_already_fought"
                ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = exception.Code, message = exception.Message }, statusCode: status);
    }
});

battleRoutes.MapGet("/{reportId:guid}", async (
    Guid characterId, Guid reportId, HttpContext context,
    BattleReportService reports, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var report = await reports.GetDetailAsync(account.AccountId, characterId, reportId, cancellationToken);
    return report is null ? Results.NotFound(new { error = "battle_report_not_found" }) : Results.Ok(report);
});

battleRoutes.MapGet("/", async (
    Guid characterId, HttpContext context, BattleReportService reports,
    int? limit, CancellationToken cancellationToken) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var history = await reports.GetHistoryAsync(account.AccountId, characterId,
        limit ?? 25, cancellationToken);
    return history is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(history);
});


var adminRoutes = app.MapGroup("/api/v1/admin").WithTags("Administration");
adminRoutes.MapGet("/me", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    var roles = await admins.GetRolesAsync(account.AccountId, ct);
    if (roles.Count == 0) return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(new { account.AccountId, account.Email, roles });
});

adminRoutes.MapGet("/players", async (string? query, int? limit, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(account.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(account.AccountId, "administrator", ct)
        && !await admins.HasRoleAsync(account.AccountId, "support", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SearchPlayersAsync(query ?? string.Empty, limit ?? 25, ct));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_search", message = ex.Message });
    }
});


adminRoutes.MapPost("/players/{accountId:guid}/status", async (Guid accountId, SetAdminPlayerStatusRequest request,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        await admins.SetPlayerStatusAsync(actor.AccountId, accountId, request.Status, request.Reason, ct);
        return Results.NoContent();
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "account_not_found" });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "status_change_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_status_request", message = ex.Message });
    }
});


adminRoutes.MapPost("/characters/{characterId:guid}/resources/grant", async (Guid characterId, AdminGrantResourcesRequest request,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        var result = await admins.GrantResourcesAsync(actor.AccountId, characterId,
            request.ResourceType, request.Amount, request.IdempotencyKey, request.Reason, ct);
        return Results.Ok(result);
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "character_not_found" });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "grant_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_grant", message = ex.Message });
    }
});


adminRoutes.MapGet("/items", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetItemCatalogAsync(ct));
});

adminRoutes.MapPost("/items", async (AdminCreateItemRequest request, HttpContext context,
    AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Created($"/api/v1/admin/items/{request.Id}",
            await admins.CreateItemDefinitionAsync(actor.AccountId, request.Id, request.DisplayName,
                request.Description, request.ItemType, request.MaxStack, request.Reason, ct));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "item_creation_rejected", message = ex.Message });
    }
    catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation)
    {
        return Results.Conflict(new { error = "item_id_exists" });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_item_definition", message = ex.Message });
    }
});

adminRoutes.MapPost("/characters/{characterId:guid}/items/grant", async (Guid characterId,
    AdminGrantItemsRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.GrantItemsAsync(actor.AccountId, characterId,
            request.ItemId, request.Amount, request.IdempotencyKey, request.Reason, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = "item_or_character_not_found", message = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "item_grant_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_item_grant", message = ex.Message });
    }
});


adminRoutes.MapPost("/characters/{characterId:guid}/castle-level", async (Guid characterId,
    AdminSetCastleLevelRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SetCastleLevelAsync(actor.AccountId, characterId,
            request.TargetLevel, request.Reason, ct));
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "character_not_found" });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "castle_level_change_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_castle_level", message = ex.Message });
    }
});


adminRoutes.MapGet("/troops", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetTroopCatalogAsync(ct));
});



adminRoutes.MapGet("/characters/{characterId:guid}/troop-inventory", async (Guid characterId,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetCharacterTroopInventoryAsync(characterId, ct));
});

adminRoutes.MapGet("/characters/{characterId:guid}/troop-assignment-targets", async (Guid characterId,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetCharacterTroopAssignmentTargetsAsync(characterId, ct));
});

adminRoutes.MapGet("/characters/{characterId:guid}/troop-allocations", async (Guid characterId,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetCharacterTroopAllocationsAsync(characterId, ct));
});

adminRoutes.MapPost("/characters/{characterId:guid}/troop-allocations", async (Guid characterId,
    AdminSetTroopAllocationRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SetTroopAllocationAsync(actor.AccountId, characterId,
            request.TroopId, request.AssignmentType, request.AssignmentId, request.Quantity,
            request.IdempotencyKey, request.Reason, ct));
    }
    catch (KeyNotFoundException ex) { return Results.NotFound(new { error = "troop_allocation_target_not_found", message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = "troop_allocation_rejected", message = ex.Message }); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = "invalid_troop_allocation", message = ex.Message }); }
});

adminRoutes.MapGet("/reward-bundles", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetRewardBundlesAsync(ct));
});

adminRoutes.MapPost("/reward-bundles", async (AdminCreateRewardBundleRequest request,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Created("/api/v1/admin/reward-bundles",
            await admins.CreateRewardBundleAsync(actor.AccountId, request.Slug, request.DisplayName,
                request.Description, request.Entries, request.Reason, ct));
    }
    catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation)
    { return Results.Conflict(new { error = "reward_bundle_slug_exists" }); }
    catch (ArgumentException ex)
    { return Results.BadRequest(new { error = "invalid_reward_bundle", message = ex.Message }); }
});

adminRoutes.MapPost("/characters/{characterId:guid}/reward-bundles/{bundleId:guid}/grant",
    async (Guid characterId, Guid bundleId, AdminGrantRewardBundleRequest request,
        HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.GrantRewardBundleAsync(actor.AccountId, characterId, bundleId,
            request.IdempotencyKey, request.Reason, ct));
    }
    catch (KeyNotFoundException ex) { return Results.NotFound(new { error = "reward_target_not_found", message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = "reward_bundle_grant_rejected", message = ex.Message }); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = "invalid_reward_bundle_grant", message = ex.Message }); }
});

adminRoutes.MapPost("/characters/{characterId:guid}/troops/grant", async (Guid characterId,
    AdminGrantTroopsRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.GrantTroopsAsync(actor.AccountId, characterId,
            request.TroopId, request.Amount, request.IdempotencyKey, request.Reason, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = "troop_or_character_not_found", message = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "troop_grant_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_troop_grant", message = ex.Message });
    }
});


adminRoutes.MapGet("/characters/{characterId:guid}/immortals", async (Guid characterId,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var result = await admins.GetCharacterImmortalsAsync(characterId, ct);
    return result is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(result);
});

adminRoutes.MapGet("/characters/{characterId:guid}/dragons", async (Guid characterId,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var result = await admins.GetCharacterDragonsAsync(characterId, ct);
    return result is null ? Results.NotFound(new { error = "character_not_found" }) : Results.Ok(result);
});

adminRoutes.MapPost("/characters/{characterId:guid}/immortals/{immortalId:guid}/progress", async (
    Guid characterId, Guid immortalId, AdminSetUnitProgressRequest request,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SetImmortalProgressAsync(actor.AccountId, characterId,
            immortalId, request.Level, request.Stars, request.Experience, request.Reason, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = "immortal_or_character_not_found", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_immortal_progress", message = ex.Message });
    }
});

adminRoutes.MapPost("/characters/{characterId:guid}/dragons/{dragonId:guid}/progress", async (
    Guid characterId, Guid dragonId, AdminSetUnitProgressRequest request,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SetDragonProgressAsync(actor.AccountId, characterId,
            dragonId, request.Level, request.Stars, request.Experience, request.Reason, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = "dragon_or_character_not_found", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_dragon_progress", message = ex.Message });
    }
});


adminRoutes.MapGet("/accounts/{accountId:guid}/roles", async (Guid accountId,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetRolesAsync(accountId, ct));
});

adminRoutes.MapPost("/accounts/{accountId:guid}/roles", async (Guid accountId,
    AdminChangeRoleRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        var changed = await admins.ChangeRoleAsync(actor.AccountId, accountId,
            request.Role, request.Grant, request.Reason, ct);
        return Results.Ok(new { changed, role = request.Role, granted = request.Grant });
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "account_not_found" });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "role_change_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_role_request", message = ex.Message });
    }
});



adminRoutes.MapGet("/dragons", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetDragonCatalogAsync(ct));
});

adminRoutes.MapPost("/characters/{characterId:guid}/dragons/grant", async (Guid characterId,
    AdminGrantDragonRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.GrantDragonAsync(actor.AccountId, characterId,
            request.DefinitionId, request.IdempotencyKey, request.Reason, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = "dragon_or_character_not_found", message = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "dragon_grant_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_dragon_grant", message = ex.Message });
    }
});


adminRoutes.MapGet("/immortals", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetImmortalCatalogAsync(ct));
});

adminRoutes.MapPost("/characters/{characterId:guid}/immortals/grant", async (Guid characterId,
    AdminGrantImmortalRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.GrantImmortalAsync(actor.AccountId, characterId,
            request.DefinitionId, request.IdempotencyKey, request.Reason, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = "immortal_or_character_not_found", message = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "immortal_grant_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_immortal_grant", message = ex.Message });
    }
});


adminRoutes.MapGet("/realms", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetRealmsAsync(ct));
});

adminRoutes.MapPost("/realms", async (AdminCreateRealmRequest request, HttpContext context,
    AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Created("/api/v1/admin/realms", await admins.CreateRealmAsync(
            actor.AccountId, request.Slug, request.DisplayName, request.Reason, ct));
    }
    catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation)
    {
        return Results.Conflict(new { error = "realm_slug_exists" });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_realm", message = ex.Message });
    }
});

adminRoutes.MapPost("/realms/{realmId:guid}/status", async (Guid realmId,
    AdminSetRealmStatusRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SetRealmStatusAsync(actor.AccountId, realmId,
            request.Status, request.Reason, ct));
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "realm_not_found" });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "realm_status_change_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_realm_status", message = ex.Message });
    }
});



adminRoutes.MapGet("/maintenance", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetMaintenanceStateAsync(ct));
});

adminRoutes.MapPost("/maintenance", async (AdminSetMaintenanceRequest request,
    HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.SetMaintenanceStateAsync(actor.AccountId,
            request.Enabled, request.Message, request.Reason, ct));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_maintenance_settings", message = ex.Message });
    }
});

adminRoutes.MapGet("/analytics/overview", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetAnalyticsSnapshotAsync(ct));
});


adminRoutes.MapGet("/events", async (HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "event_manager", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetGameEventsAsync(ct));
});

adminRoutes.MapPost("/events", async (AdminCreateGameEventRequest request, HttpContext context,
    AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "event_manager", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Created("/api/v1/admin/events", await admins.CreateGameEventAsync(actor.AccountId,
            request.Slug, request.DisplayName, request.Description, request.EventType,
            request.StartsAt, request.EndsAt, request.Reason, ct));
    }
    catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation)
    {
        return Results.Conflict(new { error = "event_slug_exists" });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_event", message = ex.Message });
    }
});

adminRoutes.MapPost("/events/{eventId:guid}/status", async (Guid eventId,
    AdminUpdateGameEventRequest request, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var actor = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (actor is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(actor.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "administrator", ct)
        && !await admins.HasRoleAsync(actor.AccountId, "event_manager", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        return Results.Ok(await admins.UpdateGameEventAsync(actor.AccountId, eventId,
            request.Status, request.StartsAt, request.EndsAt, request.Reason, ct));
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "event_not_found" });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = "event_transition_rejected", message = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_event_update", message = ex.Message });
    }
});


adminRoutes.MapGet("/audit", async (int? limit, HttpContext context, AdminService admins, CancellationToken ct) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    if (!await admins.HasRoleAsync(account.AccountId, "owner", ct)
        && !await admins.HasRoleAsync(account.AccountId, "administrator", ct))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(await admins.GetAuditAsync(limit ?? 50, ct));
});

var chatRoutes = app.MapGroup("/api/v1/characters/{characterId:guid}/chat")
    .WithTags("In-game Chat").RequireRateLimiting("chat");
chatRoutes.MapGet("/", async (Guid characterId, string? channel, long? afterId,
    HttpContext context, ChatService chat, CancellationToken ct) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try { return Results.Ok(await chat.GetMessagesAsync(account.AccountId, characterId,
        channel ?? "world", afterId ?? 0, ct)); }
    catch (ChatRequestException ex) { return Results.BadRequest(new { error = ex.Code, message = ex.Message }); }
});
chatRoutes.MapPost("/", async (Guid characterId, SendChatMessageRequest request,
    HttpContext context, ChatService chat, CancellationToken ct) =>
{
    var account = context.Items[typeof(AuthenticatedAccount)] as AuthenticatedAccount;
    if (account is null) return Results.Unauthorized();
    try
    {
        var result = await chat.SendAsync(account.AccountId, characterId, request.Message, ct);
        return Results.Ok(result);
    }
    catch (ChatRequestException ex)
    {
        var status = ex.Code == "character_not_found" ? StatusCodes.Status404NotFound
            : ex.Code is "permission_denied" or "chat_muted" ? StatusCodes.Status403Forbidden
            : StatusCodes.Status400BadRequest;
        return Results.Json(new { error = ex.Code, message = ex.Message }, statusCode: status);
    }
});

app.Run();

internal sealed record RegisterRequest(string Email, string Password);
internal sealed record SendChatMessageRequest(string Message);
internal sealed record CreateCharacterRequest(string RealmSlug, string Nickname);
internal sealed record LoginRequest(string Email, string Password);
internal sealed record StartBuildingUpgradeRequest(string IdempotencyKey);
internal sealed record StartResearchRequest(string IdempotencyKey);
internal sealed record StartTroopTrainingRequest(string TroopId, int Quantity, string IdempotencyKey);
internal sealed record SetTroopAllocationRequest(string TroopId, string AssignmentType, Guid AssignmentId, long Quantity);
internal sealed record AuthResponse(
    Guid AccountId,
    string Email,
    string AccessToken,
    DateTimeOffset ExpiresAt);

internal sealed record StartHealingRequest(string TroopId, long Quantity, string IdempotencyKey);
internal sealed record ResolveMarchBattleRequest(Guid AttackerMarchId, Guid DefenderCharacterId, Guid DefenderMarchId, string IdempotencyKey);

public sealed record DispatchMarchRequest(Guid TargetObjectId, string Mission, string IdempotencyKey);

public sealed record ResolveMonsterBattleRequest(Guid AttackerMarchId, Guid MonsterObjectId, string IdempotencyKey);

internal sealed record UpgradeImmortalSkillRequest(string IdempotencyKey);

internal sealed record SetAdminPlayerStatusRequest(string Status, string Reason);

internal sealed record AdminGrantResourcesRequest(string ResourceType, long Amount, string IdempotencyKey, string Reason);

internal sealed record AdminCreateItemRequest(string Id, string DisplayName, string Description, string ItemType, long MaxStack, string Reason);
internal sealed record AdminGrantItemsRequest(string ItemId, long Amount, string IdempotencyKey, string Reason);

internal sealed record AdminSetCastleLevelRequest(short TargetLevel, string Reason);

internal sealed record AdminGrantTroopsRequest(string TroopId, long Amount, string IdempotencyKey, string Reason);

internal sealed record AdminSetUnitProgressRequest(short Level, short Stars, long Experience, string Reason);

internal sealed record AdminChangeRoleRequest(string Role, bool Grant, string Reason);

internal sealed record AdminGrantDragonRequest(string DefinitionId, string IdempotencyKey, string Reason);

internal sealed record AdminGrantImmortalRequest(string DefinitionId, string IdempotencyKey, string Reason);

internal sealed record AdminCreateRealmRequest(string Slug, string DisplayName, string Reason);
internal sealed record AdminSetRealmStatusRequest(string Status, string Reason);

internal sealed record AdminCreateGameEventRequest(string Slug, string DisplayName, string Description,
    string EventType, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Reason);
internal sealed record AdminUpdateGameEventRequest(string Status, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, string Reason);


internal sealed record AdminSetTroopAllocationRequest(string TroopId, string AssignmentType,
    Guid AssignmentId, long Quantity, string IdempotencyKey, string Reason);
internal sealed record AdminCreateRewardBundleRequest(string Slug, string DisplayName, string Description,
    IReadOnlyList<AdminRewardBundleEntryInput> Entries, string Reason);
internal sealed record AdminGrantRewardBundleRequest(string IdempotencyKey, string Reason);

internal sealed record AdminSetMaintenanceRequest(bool Enabled, string Message, string Reason);
