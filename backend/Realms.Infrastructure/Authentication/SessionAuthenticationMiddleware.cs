using Microsoft.AspNetCore.Http;

namespace Realms.Infrastructure.Authentication;

public sealed class SessionAuthenticationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AccountAuthenticationService authentication)
    {
        var header = context.Request.Headers["Authorization"].ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = header["Bearer ".Length..].Trim();
            var account = await authentication.ValidateSessionAsync(token, context.RequestAborted);
            if (account is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "invalid_session" }, context.RequestAborted);
                return;
            }

            context.Items[typeof(AuthenticatedAccount)] = account;
        }

        await next(context);
    }
}
