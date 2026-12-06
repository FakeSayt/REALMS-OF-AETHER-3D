using Npgsql;

namespace Realms.Infrastructure.Administration;

public sealed record AdminRoleInfo(string Role, DateTimeOffset GrantedAt);
public sealed record AdminAuditEntry(Guid Id, Guid ActorAccountId, string Action, string TargetType,
    string? TargetId, string Reason, string Details, DateTimeOffset CreatedAt);
public sealed record AdminPlayerResult(Guid AccountId, string Email, string Status, DateTimeOffset CreatedAt, IReadOnlyList<string> Characters, IReadOnlyList<string> CharacterIds);\npublic sealed record AdminResourceGrantResult(Guid CharacterId, string ResourceType, long Amount, long NewBalance, bool AlreadyProcessed);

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
                       FILTER (WHERE pc.id IS NOT NULL), ARRAY[]::text[]) AS characters,
                   COALESCE(array_agg(pc.id::text ORDER BY pc.nickname)
                       FILTER (WHERE pc.id IS NOT NULL), ARRAY[]::text[]) AS character_ids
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
                reader.GetFieldValue<string[]>(4), reader.GetFieldValue<string[]>(5)));
        return results;
    }


    public async Task SetPlayerStatusAsync(Guid actorId, Guid targetAccountId, string status, string reason, CancellationToken ct = default)
    {
        if (status is not ("active" or "locked"))
            throw new ArgumentException("Status must be active or locked.", nameof(status));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length < 5 || cleanReason.Length > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));
        if (actorId == targetAccountId && status == "locked")
            throw new InvalidOperationException("You cannot lock your own administrator session.");

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var target = new NpgsqlCommand("""
            SELECT a.status, EXISTS (
                SELECT 1 FROM account_admin_roles r
                 WHERE r.account_id = a.id AND r.role = 'owner')
              FROM accounts a WHERE a.id = @id FOR UPDATE;
            """, connection, transaction))
        {
            target.Parameters.AddWithValue("id", targetAccountId);
            await using var reader = await target.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Account not found.");
            var isOwner = reader.GetBoolean(1);
            await reader.CloseAsync();
            if (isOwner && status == "locked")
                throw new InvalidOperationException("Owner accounts cannot be locked through player moderation.");
        }

        await using (var update = new NpgsqlCommand("""
            UPDATE accounts SET status = @status, updated_at = now() WHERE id = @id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("status", status);
            update.Parameters.AddWithValue("id", targetAccountId);
            await update.ExecuteNonQueryAsync(ct);
        }
        if (status == "locked")
        {
            await using var revoke = new NpgsqlCommand("""
                UPDATE account_sessions SET revoked_at = now()
                 WHERE account_id = @id AND revoked_at IS NULL;
                """, connection, transaction);
            revoke.Parameters.AddWithValue("id", targetAccountId);
            await revoke.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId,
            status == "locked" ? "player.account_locked" : "player.account_unlocked",
            "account", targetAccountId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { status }), ct);
        await transaction.CommitAsync(ct);
    }


    public async Task<AdminResourceGrantResult> GrantResourcesAsync(
        Guid actorId, Guid characterId, string resourceType, long amount,
        string idempotencyKey, string reason, CancellationToken ct = default)
    {
        var resource = resourceType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (resource is not ("food" or "wood" or "stone" or "gold" or "crystals"))
            throw new ArgumentException("Unsupported resource type.", nameof(resourceType));
        if (amount < 1 || amount > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(amount), "Grant amount must be between 1 and 1,000,000,000.");
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100)
            throw new ArgumentException("Idempotency key must contain 8 to 100 characters.", nameof(idempotencyKey));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        var ledgerKey = $"admin-grant:{actorId:N}:{characterId:N}:{key}";
        var ledgerReason = $"admin_grant:{cleanReason}";
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using (var character = new NpgsqlCommand("""
            SELECT id FROM player_characters
             WHERE id = @character_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            character.Parameters.AddWithValue("character_id", characterId);
            if (await character.ExecuteScalarAsync(ct) is null)
                throw new KeyNotFoundException("Active character not found.");
        }

        await using (var prior = new NpgsqlCommand("""
            SELECT character_id, resource_type, delta, reason
              FROM resource_transactions WHERE idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId
                    && reader.GetString(1) == resource
                    && reader.GetInt64(2) == amount
                    && reader.GetString(3) == ledgerReason;
                await reader.CloseAsync();
                if (!same)
                    throw new InvalidOperationException("This idempotency key was already used for a different grant.");
                var balance = await ReadResourceBalanceAsync(connection, transaction, characterId, resource, ct);
                await transaction.CommitAsync(ct);
                return new AdminResourceGrantResult(characterId, resource, amount, balance, true);
            }
        }

        var current = await ReadResourceBalanceAsync(connection, transaction, characterId, resource, ct);
        if (current > long.MaxValue - amount)
            throw new InvalidOperationException("Resource balance would exceed the supported limit.");
        var updated = current + amount;

        await using (var update = new NpgsqlCommand("""
            UPDATE character_resources
               SET amount = @amount, updated_at = now()
             WHERE character_id = @character_id AND resource_type = @resource;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("amount", updated);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("resource", resource);
            if (await update.ExecuteNonQueryAsync(ct) != 1)
                throw new InvalidOperationException("Character resource wallet is incomplete.");
        }

        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO resource_transactions
                (character_id, resource_type, delta, reason, reference_id, idempotency_key)
            VALUES (@character_id, @resource, @delta, @reason, @actor, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource", resource);
            ledger.Parameters.AddWithValue("delta", amount);
            ledger.Parameters.AddWithValue("reason", ledgerReason);
            ledger.Parameters.AddWithValue("actor", actorId);
            ledger.Parameters.AddWithValue("key", ledgerKey);
            await ledger.ExecuteNonQueryAsync(ct);
        }

        await WriteAuditAsync(connection, transaction, actorId, "player.resources_granted",
            "character", characterId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { resourceType = resource, amount, idempotencyKey = key }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminResourceGrantResult(characterId, resource, amount, updated, false);
    }

    private static async Task<long> ReadResourceBalanceAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid characterId,
        string resourceType, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT amount FROM character_resources
             WHERE character_id = @character_id AND resource_type = @resource
             FOR UPDATE;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("resource", resourceType);
        var result = await command.ExecuteScalarAsync(ct);
        return result is long balance ? balance
            : throw new InvalidOperationException("Character resource wallet is incomplete.");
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
