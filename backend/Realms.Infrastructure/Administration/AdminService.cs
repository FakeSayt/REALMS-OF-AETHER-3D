using Npgsql;

namespace Realms.Infrastructure.Administration;

public sealed record AdminRoleInfo(string Role, DateTimeOffset GrantedAt);
public sealed record AdminAuditEntry(Guid Id, Guid ActorAccountId, string Action, string TargetType,
    string? TargetId, string Reason, string Details, DateTimeOffset CreatedAt);
public sealed record AdminPlayerResult(Guid AccountId, string Email, string Status, DateTimeOffset CreatedAt, IReadOnlyList<string> Characters);

public sealed class AdminService(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<AdminRoleInfo>> GetRolesAsync(Guid accountId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT role, granted_at FROM account_admin_roles
             WHERE account_id = @account_id ORDER BY role;
            """, connection);
        command.Parameters.AddWithValue("account_id", accountId);
        var roles = new List<AdminRoleInfo>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            roles.Add(new AdminRoleInfo(reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1)));
        return roles;
    }

    public async Task<bool> HasAnyRoleAsync(Guid accountId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM account_admin_roles WHERE account_id = @id);", connection);
        command.Parameters.AddWithValue("id", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    public async Task<bool> HasRoleAsync(Guid accountId, string role, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM account_admin_roles
                           WHERE account_id = @id AND role = @role);
            """, connection);
        command.Parameters.AddWithValue("id", accountId);
        command.Parameters.AddWithValue("role", role);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }


    public async Task<IReadOnlyList<AdminPlayerResult>> SearchPlayersAsync(string query, int limit = 25, CancellationToken ct = default)
    {
        var term = query?.Trim() ?? string.Empty;
        if (term.Length < 2 || term.Length > 100)
            throw new ArgumentException("Search query must contain 2 to 100 characters.", nameof(query));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT a.id, a.email, a.status, a.created_at,
                   COALESCE(array_agg(pc.nickname ORDER BY pc.nickname)
                       FILTER (WHERE pc.id IS NOT NULL), ARRAY[]::text[]) AS characters
              FROM accounts a
              LEFT JOIN player_characters pc
                ON pc.account_id = a.id AND pc.deleted_at IS NULL
             WHERE strpos(lower(a.email), lower(@term)) > 0
                OR EXISTS (
                    SELECT 1 FROM player_characters matched
                     WHERE matched.account_id = a.id
                       AND matched.deleted_at IS NULL
                       AND strpos(lower(matched.nickname), lower(@term)) > 0)
             GROUP BY a.id, a.email, a.status, a.created_at
             ORDER BY a.created_at DESC
             LIMIT @limit;
            """, connection);
        command.Parameters.AddWithValue("term", term);
        command.Parameters.AddWithValue("limit", Math.Clamp(limit, 1, 50));
        var results = new List<AdminPlayerResult>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(new AdminPlayerResult(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetFieldValue<string[]>(4)));
        return results;
    }

    public async Task<IReadOnlyList<AdminAuditEntry>> GetAuditAsync(int limit, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, actor_account_id, action, target_type, target_id, reason,
                   details::text, created_at
              FROM admin_audit_log ORDER BY created_at DESC LIMIT @limit;
            """, connection);
        command.Parameters.AddWithValue("limit", Math.Clamp(limit, 1, 200));
        var entries = new List<AdminAuditEntry>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            entries.Add(new AdminAuditEntry(reader.GetGuid(0), reader.GetGuid(1),
                reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5), reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7)));
        return entries;
    }

    public static async Task WriteAuditAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid actorId, string action, string targetType, string? targetId, string reason,
        string detailsJson, CancellationToken ct = default)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO admin_audit_log(actor_account_id, action, target_type, target_id, reason, details)
            VALUES (@actor, @action, @target_type, @target_id, @reason, @details::jsonb);
            """, connection, transaction);
        command.Parameters.AddWithValue("actor", actorId);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("target_type", targetType);
        command.Parameters.AddWithValue("target_id", (object?)targetId ?? DBNull.Value);
        command.Parameters.AddWithValue("reason", reason);
        command.Parameters.AddWithValue("details", detailsJson);
        await command.ExecuteNonQueryAsync(ct);
    }
}
