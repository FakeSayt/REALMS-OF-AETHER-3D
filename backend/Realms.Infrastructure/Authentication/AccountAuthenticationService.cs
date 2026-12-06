using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Realms.Infrastructure.Authentication;

public sealed class AccountAuthenticationService(
    NpgsqlDataSource dataSource,
    PasswordHasher<PasswordSubject> passwordHasher)
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(14);

    public async Task<AuthSession> RegisterAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NormalizeEmail(email);
        ValidatePassword(password);

        var subject = new PasswordSubject();
        var passwordHash = passwordHasher.HashPassword(subject, password);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid accountId;
        try
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO accounts (email, password_hash, status)
                VALUES (@email, @password_hash, 'active')
                RETURNING id;
                """, connection, transaction);
            insert.Parameters.AddWithValue("email", normalizedEmail);
            insert.Parameters.AddWithValue("password_hash", passwordHash);
            accountId = (Guid)(await insert.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("Account insert returned no identifier."));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new AuthRequestException("email_already_registered", "An account with this email already exists.");
        }

        var session = await CreateSessionAsync(connection, transaction, accountId, normalizedEmail, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return session;
    }

    public async Task<AuthSession> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NormalizeEmail(email);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, email, password_hash, status
              FROM accounts
             WHERE lower(email) = lower(@email)
             LIMIT 1;
            """, connection);
        command.Parameters.AddWithValue("email", normalizedEmail);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw InvalidCredentials();

        var accountId = reader.GetGuid(0);
        var storedEmail = reader.GetString(1);
        var storedHash = reader.IsDBNull(2) ? null : reader.GetString(2);
        var status = reader.GetString(3);
        await reader.CloseAsync();

        if (storedHash is null || status != "active")
            throw InvalidCredentials();

        var verification = passwordHasher.VerifyHashedPassword(new PasswordSubject(), storedHash, password);
        if (verification == PasswordVerificationResult.Failed)
            throw InvalidCredentials();

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            var upgradedHash = passwordHasher.HashPassword(new PasswordSubject(), password);
            await using var update = new NpgsqlCommand(
                "UPDATE accounts SET password_hash = @hash, updated_at = now() WHERE id = @id;",
                connection);
            update.Parameters.AddWithValue("hash", upgradedHash);
            update.Parameters.AddWithValue("id", accountId);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = await CreateSessionAsync(connection, transaction, accountId, storedEmail, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return session;
    }

    public async Task<AuthenticatedAccount?> ValidateSessionAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || accessToken.Length > 256)
            return null;

        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(accessToken));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT a.id, a.email
              FROM account_sessions s
              JOIN accounts a ON a.id = s.account_id
             WHERE s.token_hash = @token_hash
               AND s.expires_at > now()
               AND s.revoked_at IS NULL
               AND a.status = 'active'
             LIMIT 1;
            """, connection);
        command.Parameters.AddWithValue("token_hash", tokenHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AuthenticatedAccount(reader.GetGuid(0), reader.GetString(1))
            : null;
    }

    public async Task RevokeSessionAsync(
        string accessToken,
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || accessToken.Length > 256)
            return;

        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(accessToken));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE account_sessions
               SET revoked_at = now()
             WHERE account_id = @account_id
               AND token_hash = @token_hash
               AND revoked_at IS NULL;
            """, connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("token_hash", tokenHash);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<AuthSession> CreateSessionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid accountId,
        string email,
        CancellationToken cancellationToken)
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        var expiresAt = DateTimeOffset.UtcNow.Add(SessionLifetime);

        await using var command = new NpgsqlCommand("""
            INSERT INTO account_sessions (account_id, token_hash, expires_at)
            VALUES (@account_id, @token_hash, @expires_at);
            """, connection, transaction);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("token_hash", tokenHash);
        command.Parameters.AddWithValue("expires_at", expiresAt);
        await command.ExecuteNonQueryAsync(cancellationToken);

        return new AuthSession(accountId, email, rawToken, expiresAt);
    }

    private static string NormalizeEmail(string email)
    {
        var normalized = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 320)
            throw new AuthRequestException("invalid_email", "Enter a valid email address.");

        try
        {
            var parsed = new MailAddress(normalized);
            if (!string.Equals(parsed.Address, normalized, StringComparison.OrdinalIgnoreCase))
                throw new FormatException();
        }
        catch (FormatException)
        {
            throw new AuthRequestException("invalid_email", "Enter a valid email address.");
        }

        return normalized;
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 12 || password.Length > 256)
            throw new AuthRequestException("weak_password", "Password must contain between 12 and 256 characters.");
    }

    private static AuthRequestException InvalidCredentials() =>
        new("invalid_credentials", "Email or password is incorrect.");
}
