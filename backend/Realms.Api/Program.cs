using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;
using Realms.Infrastructure;
using Realms.Infrastructure.Authentication;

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
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseMiddleware<SessionAuthenticationMiddleware>();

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

app.Run();

internal sealed record RegisterRequest(string Email, string Password);
internal sealed record LoginRequest(string Email, string Password);
internal sealed record AuthResponse(
    Guid AccountId,
    string Email,
    string AccessToken,
    DateTimeOffset ExpiresAt);
