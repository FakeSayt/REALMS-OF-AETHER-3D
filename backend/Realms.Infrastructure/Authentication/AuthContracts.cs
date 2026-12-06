namespace Realms.Infrastructure.Authentication;

public sealed record AuthSession(
    Guid AccountId,
    string Email,
    string AccessToken,
    DateTimeOffset ExpiresAt);

public sealed record AuthenticatedAccount(Guid AccountId, string Email);

public sealed class AuthRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

internal sealed class PasswordSubject
{
}
