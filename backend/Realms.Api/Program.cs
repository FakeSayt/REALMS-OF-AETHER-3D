using Realms.Infrastructure;
using Realms.Infrastructure.Authentication;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddRealmsInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseHttpsRedirection();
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
});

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
});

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
