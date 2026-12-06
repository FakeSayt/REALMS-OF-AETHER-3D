using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Realms.Infrastructure.Authentication;

namespace Realms.Infrastructure.Administration;

/// <summary>
/// Creates or promotes the explicitly configured bootstrap owner. No default credentials exist.
/// Never set these variables on a public deployment without a secret manager and deliberate approval.
/// </summary>
public sealed class AdminBootstrapper(
    NpgsqlDataSource dataSource,
    PasswordHasher<PasswordSubject> passwordHasher)
{
    public async Task InitializeAsync(string? email, string? password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(password))
            return;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)
            || password.Length < 16 || password.Length > 256)
            throw new InvalidOperationException(
                "Admin bootstrap requires ADMIN_BOOTSTRAP_EMAIL and ADMIN_BOOTSTRAP_PASSWORD (16-256 characters).");

        var normalizedEmail = email.Trim().ToLowerInvariant();
        try
        {
            if (new MailAddress(normalizedEmail).Address != normalizedEmail)
                throw new FormatException();
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("ADMIN_BOOTSTRAP_EMAIL must be a valid email address.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var passwordHash = passwordHasher.HashPassword(new PasswordSubject(), password);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO accounts(email, password_hash, status)
            VALUES (@email, @hash, 'active')
            ON CONFLICT ((lower(email))) DO NOTHING;
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("email", normalizedEmail);
            insert.Parameters.AddWithValue("hash", passwordHash);
            await insert.ExecuteNonQueryAsync(ct);
        }

        Guid accountId;
        await using (var lookup = new NpgsqlCommand(
            "SELECT id FROM accounts WHERE lower(email) = lower(@email) FOR UPDATE;", connection, transaction))
        {
            lookup.Parameters.AddWithValue("email", normalizedEmail);
            accountId = (Guid)(await lookup.ExecuteScalarAsync(ct)
                ?? throw new InvalidOperationException("Bootstrap owner account could not be loaded."));
        }

        var roleCreated = 0;
        await using (var role = new NpgsqlCommand("""
            INSERT INTO account_admin_roles(account_id, role)
            VALUES (@account_id, 'owner') ON CONFLICT DO NOTHING;
            """, connection, transaction))
        {
            role.Parameters.AddWithValue("account_id", accountId);
            roleCreated = await role.ExecuteNonQueryAsync(ct);
        }

        if (roleCreated == 1)
        {
            await AdminService.WriteAuditAsync(connection, transaction, accountId,
                "admin.bootstrap_owner", "account", accountId.ToString(),
                "Owner role granted by explicit environment bootstrap",
                "{\"source\":\"environment_bootstrap\"}", ct);
        }

        await transaction.CommitAsync(ct);
    }
}
