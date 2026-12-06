var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseHttpsRedirection();

app.MapGet("/", () => Results.Ok(new
{
    name = "REALMS OF AETHER 3D API",
    version = "0.1.0",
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

app.Run();
