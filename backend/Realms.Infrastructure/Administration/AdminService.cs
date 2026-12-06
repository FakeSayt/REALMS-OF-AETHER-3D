using Npgsql;

namespace Realms.Infrastructure.Administration;

public sealed record AdminRoleInfo(string Role, DateTimeOffset GrantedAt);
public sealed record AdminAuditEntry(Guid Id, Guid ActorAccountId, string Action, string TargetType,
    string? TargetId, string Reason, string Details, DateTimeOffset CreatedAt);
public sealed record AdminPlayerResult(Guid AccountId, string Email, string Status, DateTimeOffset CreatedAt, IReadOnlyList<string> Characters, IReadOnlyList<string> CharacterIds);
public sealed record AdminResourceGrantResult(Guid CharacterId, string ResourceType, long Amount, long NewBalance, bool AlreadyProcessed);
public sealed record AdminItemDefinition(string Id, string DisplayName, string Description, string ItemType, long MaxStack, bool IsActive);
public sealed record AdminItemGrantResult(Guid CharacterId, string ItemId, long Amount, long NewQuantity, bool AlreadyProcessed);
public sealed record AdminCastleLevelResult(Guid CharacterId, short PreviousLevel, short NewLevel);
public sealed record AdminTroopDefinition(string Id, string DisplayName, string TroopClass, short Tier, short BarracksLevelRequired);
public sealed record AdminTroopGrantResult(Guid CharacterId, string TroopId, long Amount, long NewQuantity, bool AlreadyProcessed);
public sealed record AdminOwnedUnitProgress(Guid Id, string DefinitionId, string Name, short Level, short Stars, long Experience);
public sealed record AdminDragonCatalogEntry(string Id, string Name, string Element, int BaseAttack, int BaseDefense, int BaseHealth);
public sealed record AdminDragonGrantResult(Guid CharacterId, Guid DragonId, string DefinitionId, string Name, bool AlreadyProcessed = false);
public sealed record AdminImmortalCatalogEntry(string Id, string Name, string Role, string Rarity, string Element, int BaseAttack, int BaseDefense, int BaseHealth);
public sealed record AdminImmortalGrantResult(Guid CharacterId, Guid ImmortalId, string DefinitionId, string Name, bool AlreadyProcessed = false);
public sealed record AdminRealmSummary(Guid Id, string Slug, string DisplayName, string Status, DateTimeOffset CreatedAt, int ActiveCharacters);
public sealed record AdminMaintenanceState(bool Enabled, string Message, Guid? UpdatedBy, DateTimeOffset UpdatedAt);
public sealed record AdminAnalyticsSnapshot(long TotalAccounts, long ActiveAccounts, long ActiveCharacters, long OpenRealms, long ChatMessagesLast24Hours, long AdminActionsLast24Hours, DateTimeOffset GeneratedAt);

public sealed record AdminTroopAllocation(Guid CharacterId, string TroopId, string AssignmentType, Guid AssignmentId, long Quantity);
public sealed record AdminCharacterTroopSummary(string TroopId, string DisplayName, short Tier, long HealthyQuantity, long WoundedQuantity, long AllocatedQuantity, long AvailableQuantity);
public sealed record AdminTroopAssignmentTarget(Guid Id, string AssignmentType, string DisplayName, bool IsAvailable, string Status);
public sealed record AdminTroopAllocationChangeResult(Guid CharacterId, string TroopId, string AssignmentType, Guid AssignmentId, long Quantity, bool AlreadyProcessed);
public sealed record AdminRewardBundleEntryInput(string RewardType, string? ResourceType, string? ItemId, string? TroopId, long Amount);
public sealed record AdminRewardBundleEntry(string RewardType, string? ResourceType, string? ItemId, string? TroopId, long Amount);
public sealed record AdminRewardBundle(Guid Id, string Slug, string DisplayName, string Description, bool IsActive, IReadOnlyList<AdminRewardBundleEntry> Entries);
public sealed record AdminRewardBundleGrantResult(Guid GrantId, Guid BundleId, Guid CharacterId, bool AlreadyProcessed);

public sealed record AdminGameEvent(Guid Id, string Slug, string DisplayName, string Description, string EventType, string Status, DateTimeOffset StartsAt, DateTimeOffset EndsAt, DateTimeOffset CreatedAt);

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


    public async Task<bool> ChangeRoleAsync(
        Guid actorId, Guid targetAccountId, string role, bool grant,
        string reason, CancellationToken ct = default)
    {
        var normalizedRole = role?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedRole is not ("owner" or "administrator" or "moderator" or "support" or "event_manager"))
            throw new ArgumentException("Unsupported admin role.", nameof(role));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var roleLock = new NpgsqlCommand("SELECT pg_advisory_xact_lock(731904221);", connection, transaction))
            await roleLock.ExecuteNonQueryAsync(ct);

        await using (var exists = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM accounts WHERE id = @id);", connection, transaction))
        {
            exists.Parameters.AddWithValue("id", targetAccountId);
            if (!(bool)(await exists.ExecuteScalarAsync(ct) ?? false))
                throw new KeyNotFoundException("Account not found.");
        }

        if (!grant)
        {
            await using var assigned = new NpgsqlCommand("""
                SELECT EXISTS (SELECT 1 FROM account_admin_roles
                 WHERE account_id = @account AND role = @role);
                """, connection, transaction);
            assigned.Parameters.AddWithValue("account", targetAccountId);
            assigned.Parameters.AddWithValue("role", normalizedRole);
            if (!(bool)(await assigned.ExecuteScalarAsync(ct) ?? false))
            {
                await transaction.CommitAsync(ct);
                return false;
            }
        }

        if (!grant && normalizedRole == "owner" && actorId == targetAccountId)
            throw new InvalidOperationException("You cannot revoke your own owner role.");

        if (!grant && normalizedRole == "owner")
        {
            await using var owners = new NpgsqlCommand(
                "SELECT count(*) FROM account_admin_roles WHERE role = 'owner';", connection, transaction);
            var ownerCount = Convert.ToInt32(await owners.ExecuteScalarAsync(ct));
            if (ownerCount <= 1)
                throw new InvalidOperationException("The final owner role cannot be removed.");
        }

        int changed;
        if (grant)
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO account_admin_roles(account_id, role, granted_by)
                VALUES (@account, @role, @actor)
                ON CONFLICT (account_id, role) DO NOTHING;
                """, connection, transaction);
            command.Parameters.AddWithValue("account", targetAccountId);
            command.Parameters.AddWithValue("role", normalizedRole);
            command.Parameters.AddWithValue("actor", actorId);
            changed = await command.ExecuteNonQueryAsync(ct);
        }
        else
        {
            await using var command = new NpgsqlCommand("""
                DELETE FROM account_admin_roles WHERE account_id = @account AND role = @role;
                """, connection, transaction);
            command.Parameters.AddWithValue("account", targetAccountId);
            command.Parameters.AddWithValue("role", normalizedRole);
            changed = await command.ExecuteNonQueryAsync(ct);
        }

        if (changed > 0)
            await WriteAuditAsync(connection, transaction, actorId,
                grant ? "admin.role_granted" : "admin.role_revoked",
                "account", targetAccountId.ToString(), cleanReason,
                System.Text.Json.JsonSerializer.Serialize(new { role = normalizedRole }), ct);
        await transaction.CommitAsync(ct);
        return changed > 0;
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


    public async Task<IReadOnlyList<AdminItemDefinition>> GetItemCatalogAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, display_name, description, item_type, max_stack, is_active
              FROM item_definitions ORDER BY item_type, display_name;
            """, connection);
        var items = new List<AdminItemDefinition>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            items.Add(new AdminItemDefinition(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3), reader.GetInt64(4), reader.GetBoolean(5)));
        return items;
    }

    public async Task<AdminItemDefinition> CreateItemDefinitionAsync(
        Guid actorId, string itemId, string displayName, string description,
        string itemType, long maxStack, string reason, CancellationToken ct = default)
    {
        var id = itemId?.Trim().ToLowerInvariant() ?? string.Empty;
        var name = displayName?.Trim() ?? string.Empty;
        var details = description?.Trim() ?? string.Empty;
        var type = itemType?.Trim().ToLowerInvariant() ?? string.Empty;
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9][a-z0-9_-]{2,63}$"))
            throw new ArgumentException("Item ID must be 3–64 lowercase letters, digits, '_' or '-'.", nameof(itemId));
        if (name.Length is < 3 or > 80 || details.Length > 500)
            throw new ArgumentException("Display name must be 3–80 characters and description at most 500.", nameof(displayName));
        if (type is not ("speedup" or "protection" or "teleport" or "experience" or "resource_pack" or "misc"))
            throw new ArgumentException("Unsupported item type.", nameof(itemType));
        if (maxStack is < 1 or > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(maxStack));
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var exists = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM item_definitions WHERE id = @id);", connection, transaction))
        {
            exists.Parameters.AddWithValue("id", id);
            if ((bool)(await exists.ExecuteScalarAsync(ct) ?? false))
                throw new InvalidOperationException("An item with this ID already exists.");
        }

        await using (var insert = new NpgsqlCommand("""
            INSERT INTO item_definitions (id, display_name, description, item_type, max_stack)
            VALUES (@id, @name, @description, @type, @max_stack);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("description", details);
            insert.Parameters.AddWithValue("type", type);
            insert.Parameters.AddWithValue("max_stack", maxStack);
            await insert.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "items.definition_created",
            "item", id, cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { displayName = name, itemType = type, maxStack }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminItemDefinition(id, name, details, type, maxStack, true);
    }

    public async Task<AdminItemGrantResult> GrantItemsAsync(
        Guid actorId, Guid characterId, string itemId, long amount,
        string idempotencyKey, string reason, CancellationToken ct = default)
    {
        var id = itemId?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9][a-z0-9_-]{2,63}$"))
            throw new ArgumentException("Invalid item ID.", nameof(itemId));
        if (amount < 1 || amount > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(amount), "Grant amount must be between 1 and 1,000,000.");
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100)
            throw new ArgumentException("Idempotency key must contain 8 to 100 characters.", nameof(idempotencyKey));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));
        var ledgerKey = $"admin-item-grant:{actorId:N}:{characterId:N}:{key}";
        var ledgerReason = $"admin_item_grant:{cleanReason}";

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
            SELECT character_id, item_id, delta, reason
              FROM item_transactions WHERE idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId && reader.GetString(1) == id
                    && reader.GetInt64(2) == amount && reader.GetString(3) == ledgerReason;
                await reader.CloseAsync();
                if (!same)
                    throw new InvalidOperationException("This idempotency key was already used for a different item grant.");
                var existing = await ReadItemQuantityAsync(connection, transaction, characterId, id, ct);
                await transaction.CommitAsync(ct);
                return new AdminItemGrantResult(characterId, id, amount, existing, true);
            }
        }

        long maxStack;
        await using (var definition = new NpgsqlCommand("""
            SELECT max_stack FROM item_definitions WHERE id = @id AND is_active = TRUE;
            """, connection, transaction))
        {
            definition.Parameters.AddWithValue("id", id);
            var result = await definition.ExecuteScalarAsync(ct);
            if (result is not long value)
                throw new KeyNotFoundException("Active item definition not found.");
            maxStack = value;
        }

        await using (var ensure = new NpgsqlCommand("""
            INSERT INTO character_items (character_id, item_id, quantity)
            VALUES (@character_id, @item_id, 0)
            ON CONFLICT (character_id, item_id) DO NOTHING;
            """, connection, transaction))
        {
            ensure.Parameters.AddWithValue("character_id", characterId);
            ensure.Parameters.AddWithValue("item_id", id);
            await ensure.ExecuteNonQueryAsync(ct);
        }
        var current = await ReadItemQuantityAsync(connection, transaction, characterId, id, ct);
        if (current > maxStack - amount)
            throw new InvalidOperationException($"Item stack limit is {maxStack}.");
        var updated = current + amount;

        await using (var update = new NpgsqlCommand("""
            UPDATE character_items SET quantity = @quantity, updated_at = now()
             WHERE character_id = @character_id AND item_id = @item_id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("quantity", updated);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("item_id", id);
            await update.ExecuteNonQueryAsync(ct);
        }
        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO item_transactions
                (character_id, item_id, delta, reason, reference_id, idempotency_key)
            VALUES (@character_id, @item_id, @delta, @reason, @actor, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("item_id", id);
            ledger.Parameters.AddWithValue("delta", amount);
            ledger.Parameters.AddWithValue("reason", ledgerReason);
            ledger.Parameters.AddWithValue("actor", actorId);
            ledger.Parameters.AddWithValue("key", ledgerKey);
            await ledger.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "player.items_granted",
            "character", characterId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { itemId = id, amount, idempotencyKey = key }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminItemGrantResult(characterId, id, amount, updated, false);
    }

    private static async Task<long> ReadItemQuantityAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid characterId,
        string itemId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT quantity FROM character_items
             WHERE character_id = @character_id AND item_id = @item_id
             FOR UPDATE;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("item_id", itemId);
        var result = await command.ExecuteScalarAsync(ct);
        return result is long quantity ? quantity
            : throw new InvalidOperationException("Character item inventory is incomplete.");
    }


    public async Task<AdminCastleLevelResult> SetCastleLevelAsync(
        Guid actorId, Guid characterId, short targetLevel, string reason, CancellationToken ct = default)
    {
        if (targetLevel is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(targetLevel), "Castle level must be between 1 and 50.");
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        short previousLevel;
        await using (var character = new NpgsqlCommand("""
            SELECT castle_level FROM player_characters
             WHERE id = @character_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            character.Parameters.AddWithValue("character_id", characterId);
            var result = await character.ExecuteScalarAsync(ct);
            if (result is not short level)
                throw new KeyNotFoundException("Active character not found.");
            previousLevel = level;
        }

        if (previousLevel == targetLevel)
            throw new InvalidOperationException("Character already has this Castle level.");

        await using (var mainCastleQueue = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM construction_queue
                 WHERE character_id = @character_id AND building_id = 'main_castle');
            """, connection, transaction))
        {
            mainCastleQueue.Parameters.AddWithValue("character_id", characterId);
            if ((bool)(await mainCastleQueue.ExecuteScalarAsync(ct) ?? false))
                throw new InvalidOperationException("Cannot override Castle level while a Main Castle upgrade is queued.");
        }

        await using (var levelGuard = new NpgsqlCommand("""
            SELECT COALESCE(max(GREATEST(b.level, COALESCE(q.target_level, 0))), 0)
              FROM character_buildings b
              LEFT JOIN construction_queue q
                ON q.character_id = b.character_id AND q.building_id = b.building_id
             WHERE b.character_id = @character_id AND b.building_id <> 'main_castle';
            """, connection, transaction))
        {
            levelGuard.Parameters.AddWithValue("character_id", characterId);
            var highestBuildingLevel = Convert.ToInt16(await levelGuard.ExecuteScalarAsync(ct));
            if (targetLevel < highestBuildingLevel)
                throw new InvalidOperationException($"Castle level cannot be lower than the current or queued level of another building ({highestBuildingLevel}).");
        }

        await using (var updateCharacter = new NpgsqlCommand("""
            UPDATE player_characters SET castle_level = @level WHERE id = @character_id;
            """, connection, transaction))
        {
            updateCharacter.Parameters.AddWithValue("level", targetLevel);
            updateCharacter.Parameters.AddWithValue("character_id", characterId);
            await updateCharacter.ExecuteNonQueryAsync(ct);
        }
        await using (var updateBuilding = new NpgsqlCommand("""
            UPDATE character_buildings SET level = @level, updated_at = now()
             WHERE character_id = @character_id AND building_id = 'main_castle';
            """, connection, transaction))
        {
            updateBuilding.Parameters.AddWithValue("level", targetLevel);
            updateBuilding.Parameters.AddWithValue("character_id", characterId);
            if (await updateBuilding.ExecuteNonQueryAsync(ct) != 1)
                throw new InvalidOperationException("Main Castle building row is missing.");
        }

        await WriteAuditAsync(connection, transaction, actorId, "player.castle_level_changed",
            "character", characterId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { previousLevel, newLevel = targetLevel }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminCastleLevelResult(characterId, previousLevel, targetLevel);
    }


    public async Task<IReadOnlyList<AdminTroopDefinition>> GetTroopCatalogAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, display_name, troop_class, tier, barracks_level_required
              FROM troop_definitions ORDER BY troop_class, tier;
            """, connection);
        var troops = new List<AdminTroopDefinition>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            troops.Add(new AdminTroopDefinition(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4)));
        return troops;
    }

    public async Task<AdminTroopGrantResult> GrantTroopsAsync(
        Guid actorId, Guid characterId, string troopId, long amount,
        string idempotencyKey, string reason, CancellationToken ct = default)
    {
        var id = troopId?.Trim().ToLowerInvariant() ?? string.Empty;
        if (id.Length is < 3 or > 64 || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9][a-z0-9_-]*$"))
            throw new ArgumentException("Invalid troop ID.", nameof(troopId));
        if (amount < 1 || amount > 100_000_000)
            throw new ArgumentOutOfRangeException(nameof(amount), "Troop grant must be between 1 and 100,000,000.");
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100)
            throw new ArgumentException("Idempotency key must contain 8 to 100 characters.", nameof(idempotencyKey));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));
        var ledgerKey = $"admin-troop-grant:{actorId:N}:{characterId:N}:{key}";
        var ledgerReason = $"admin_troop_grant:{cleanReason}";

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
            SELECT character_id, troop_id, delta, reason
              FROM troop_transactions WHERE idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId && reader.GetString(1) == id
                    && reader.GetInt64(2) == amount && reader.GetString(3) == ledgerReason;
                await reader.CloseAsync();
                if (!same)
                    throw new InvalidOperationException("This idempotency key was already used for a different troop grant.");
                var existing = await ReadTroopQuantityAsync(connection, transaction, characterId, id, ct);
                await transaction.CommitAsync(ct);
                return new AdminTroopGrantResult(characterId, id, amount, existing, true);
            }
        }

        await using (var definition = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM troop_definitions WHERE id = @id);", connection, transaction))
        {
            definition.Parameters.AddWithValue("id", id);
            if (!(bool)(await definition.ExecuteScalarAsync(ct) ?? false))
                throw new KeyNotFoundException("Troop definition not found.");
        }

        var current = await ReadTroopQuantityAsync(connection, transaction, characterId, id, ct);
        if (current > long.MaxValue - amount)
            throw new InvalidOperationException("Troop quantity would exceed the supported limit.");
        var updated = current + amount;

        await using (var update = new NpgsqlCommand("""
            UPDATE character_troops SET quantity = @quantity, updated_at = now()
             WHERE character_id = @character_id AND troop_id = @troop_id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("quantity", updated);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("troop_id", id);
            if (await update.ExecuteNonQueryAsync(ct) != 1)
                throw new InvalidOperationException("Character troop inventory row is missing.");
        }
        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO troop_transactions
                (character_id, troop_id, delta, reason, reference_id, idempotency_key)
            VALUES (@character_id, @troop_id, @delta, @reason, @actor, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("troop_id", id);
            ledger.Parameters.AddWithValue("delta", amount);
            ledger.Parameters.AddWithValue("reason", ledgerReason);
            ledger.Parameters.AddWithValue("actor", actorId);
            ledger.Parameters.AddWithValue("key", ledgerKey);
            await ledger.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "player.troops_granted",
            "character", characterId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { troopId = id, amount, idempotencyKey = key }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminTroopGrantResult(characterId, id, amount, updated, false);
    }

    private static async Task<long> ReadTroopQuantityAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid characterId,
        string troopId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT quantity FROM character_troops
             WHERE character_id = @character_id AND troop_id = @troop_id
             FOR UPDATE;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("troop_id", troopId);
        var result = await command.ExecuteScalarAsync(ct);
        return result is long quantity ? quantity
            : throw new InvalidOperationException("Character troop inventory row is missing.");
    }




    public async Task<IReadOnlyList<AdminCharacterTroopSummary>> GetCharacterTroopInventoryAsync(
        Guid characterId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT t.troop_id, d.display_name, d.tier, t.quantity, t.wounded,
                   COALESCE(a.allocated, 0)::bigint,
                   GREATEST(t.quantity - COALESCE(a.allocated, 0), 0)::bigint
              FROM character_troops t
              JOIN player_characters pc ON pc.id = t.character_id AND pc.deleted_at IS NULL
              JOIN troop_definitions d ON d.id = t.troop_id
              LEFT JOIN (
                  SELECT character_id, troop_id, sum(quantity)::bigint AS allocated
                    FROM troop_allocations WHERE character_id = @character
                   GROUP BY character_id, troop_id
              ) a ON a.character_id = t.character_id AND a.troop_id = t.troop_id
             WHERE t.character_id = @character
             ORDER BY d.troop_class, d.tier;
            """, connection);
        command.Parameters.AddWithValue("character", characterId);
        var rows = new List<AdminCharacterTroopSummary>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new AdminCharacterTroopSummary(reader.GetString(0), reader.GetString(1),
                reader.GetInt16(2), reader.GetInt64(3), reader.GetInt64(4),
                reader.GetInt64(5), reader.GetInt64(6)));
        return rows;
    }

    public async Task<IReadOnlyList<AdminTroopAssignmentTarget>> GetCharacterTroopAssignmentTargetsAsync(
        Guid characterId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, 'march'::text, display_name,
                   (is_unlocked AND status = 'idle') AS is_available, status
              FROM character_marches WHERE character_id = @character
            UNION ALL
            SELECT id, 'garrison'::text, 'Garrison', TRUE, 'available'::text
              FROM character_garrisons WHERE character_id = @character
            ORDER BY 2, 3;
            """, connection);
        command.Parameters.AddWithValue("character", characterId);
        var rows = new List<AdminTroopAssignmentTarget>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new AdminTroopAssignmentTarget(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetBoolean(3), reader.GetString(4)));
        return rows;
    }

    public async Task<IReadOnlyList<AdminTroopAllocation>> GetCharacterTroopAllocationsAsync(
        Guid characterId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT a.character_id, a.troop_id, a.assignment_type, a.assignment_id, a.quantity
              FROM troop_allocations a
              JOIN player_characters pc ON pc.id = a.character_id
             WHERE a.character_id = @character_id AND pc.deleted_at IS NULL
             ORDER BY a.assignment_type, a.assignment_id, a.troop_id;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        var rows = new List<AdminTroopAllocation>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(new AdminTroopAllocation(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetGuid(3), reader.GetInt64(4)));
        return rows;
    }

    public async Task<AdminTroopAllocationChangeResult> SetTroopAllocationAsync(
        Guid actorId, Guid characterId, string troopId, string assignmentType,
        Guid assignmentId, long quantity, string idempotencyKey, string reason,
        CancellationToken ct = default)
    {
        var troop = troopId?.Trim().ToLowerInvariant() ?? string.Empty;
        var type = assignmentType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (type is not ("march" or "garrison") || assignmentId == Guid.Empty)
            throw new ArgumentException("A valid March or garrison assignment is required.");
        if (quantity is < 0 or > 100_000_000)
            throw new ArgumentOutOfRangeException(nameof(quantity), "Allocation must be between 0 and 100,000,000.");
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100)
            throw new ArgumentException("Idempotency key must contain 8 to 100 characters.");
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.");
        var ledgerKey = $"admin-troop-allocation:{actorId:N}:{characterId:N}:{key}";

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var prior = new NpgsqlCommand("""
            SELECT character_id, troop_id, assignment_type, assignment_id, quantity, reason
              FROM admin_troop_allocation_changes WHERE idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId && reader.GetString(1) == troop
                    && reader.GetString(2) == type && reader.GetGuid(3) == assignmentId
                    && reader.GetInt64(4) == quantity && reader.GetString(5) == cleanReason;
                await reader.CloseAsync();
                if (!same) throw new InvalidOperationException("This idempotency key was already used for a different allocation change.");
                await transaction.CommitAsync(ct);
                return new AdminTroopAllocationChangeResult(characterId, troop, type, assignmentId, quantity, true);
            }
        }

        await using (var owner = new NpgsqlCommand("""
            SELECT 1 FROM player_characters WHERE id = @character_id AND deleted_at IS NULL FOR UPDATE;
            """, connection, transaction))
        {
            owner.Parameters.AddWithValue("character_id", characterId);
            if (await owner.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException("Active character not found.");
        }

        // Recheck after the character lock so concurrent retries with the same key are idempotent.
        await using (var retry = new NpgsqlCommand("""
            SELECT character_id, troop_id, assignment_type, assignment_id, quantity, reason
              FROM admin_troop_allocation_changes WHERE idempotency_key = @key;
            """, connection, transaction))
        {
            retry.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await retry.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId && reader.GetString(1) == troop
                    && reader.GetString(2) == type && reader.GetGuid(3) == assignmentId
                    && reader.GetInt64(4) == quantity && reader.GetString(5) == cleanReason;
                await reader.CloseAsync();
                if (!same) throw new InvalidOperationException("This idempotency key was already used for a different allocation change.");
                await transaction.CommitAsync(ct);
                return new AdminTroopAllocationChangeResult(characterId, troop, type, assignmentId, quantity, true);
            }
        }

        await using (var target = new NpgsqlCommand(type == "march" ? """
            SELECT EXISTS (SELECT 1 FROM character_marches
             WHERE id = @assignment_id AND character_id = @character_id
               AND is_unlocked = TRUE AND status = 'idle');
            """ : """
            SELECT EXISTS (SELECT 1 FROM character_garrisons
             WHERE id = @assignment_id AND character_id = @character_id);
            """, connection, transaction))
        {
            target.Parameters.AddWithValue("assignment_id", assignmentId);
            target.Parameters.AddWithValue("character_id", characterId);
            if (!(bool)(await target.ExecuteScalarAsync(ct) ?? false))
                throw new InvalidOperationException("The selected March or garrison is unavailable or belongs to another character.");
        }

        long healthy;
        await using (var inventory = new NpgsqlCommand("""
            SELECT quantity FROM character_troops
             WHERE character_id = @character_id AND troop_id = @troop_id FOR UPDATE;
            """, connection, transaction))
        {
            inventory.Parameters.AddWithValue("character_id", characterId);
            inventory.Parameters.AddWithValue("troop_id", troop);
            var value = await inventory.ExecuteScalarAsync(ct);
            if (value is null) throw new KeyNotFoundException("Troop inventory row not found.");
            healthy = (long)value;
        }

        await using (var sum = new NpgsqlCommand("""
            SELECT COALESCE(sum(quantity), 0)::bigint FROM troop_allocations
             WHERE character_id = @character_id AND troop_id = @troop_id
               AND NOT (assignment_type = @type AND assignment_id = @assignment_id);
            """, connection, transaction))
        {
            sum.Parameters.AddWithValue("character_id", characterId);
            sum.Parameters.AddWithValue("troop_id", troop);
            sum.Parameters.AddWithValue("type", type);
            sum.Parameters.AddWithValue("assignment_id", assignmentId);
            var elsewhere = (long)(await sum.ExecuteScalarAsync(ct) ?? 0L);
            var available = healthy >= elsewhere ? healthy - elsewhere : 0;
            if (quantity > available)
                throw new InvalidOperationException($"Only {available} unallocated healthy troops are available.");
        }

        if (quantity == 0)
        {
            await using var delete = new NpgsqlCommand("""
                DELETE FROM troop_allocations WHERE character_id = @character_id AND troop_id = @troop_id
                  AND assignment_type = @type AND assignment_id = @assignment_id;
                """, connection, transaction);
            delete.Parameters.AddWithValue("character_id", characterId);
            delete.Parameters.AddWithValue("troop_id", troop);
            delete.Parameters.AddWithValue("type", type);
            delete.Parameters.AddWithValue("assignment_id", assignmentId);
            await delete.ExecuteNonQueryAsync(ct);
        }
        else
        {
            await using var upsert = new NpgsqlCommand("""
                INSERT INTO troop_allocations(character_id, troop_id, assignment_type, assignment_id, quantity)
                VALUES (@character_id, @troop_id, @type, @assignment_id, @quantity)
                ON CONFLICT(character_id, troop_id, assignment_type, assignment_id)
                DO UPDATE SET quantity = EXCLUDED.quantity;
                """, connection, transaction);
            upsert.Parameters.AddWithValue("character_id", characterId);
            upsert.Parameters.AddWithValue("troop_id", troop);
            upsert.Parameters.AddWithValue("type", type);
            upsert.Parameters.AddWithValue("assignment_id", assignmentId);
            upsert.Parameters.AddWithValue("quantity", quantity);
            await upsert.ExecuteNonQueryAsync(ct);
        }

        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO admin_troop_allocation_changes
                (actor_account_id, character_id, troop_id, assignment_type, assignment_id,
                 quantity, reason, idempotency_key)
            VALUES (@actor, @character_id, @troop_id, @type, @assignment_id, @quantity, @reason, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("actor", actorId);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("troop_id", troop);
            ledger.Parameters.AddWithValue("type", type);
            ledger.Parameters.AddWithValue("assignment_id", assignmentId);
            ledger.Parameters.AddWithValue("quantity", quantity);
            ledger.Parameters.AddWithValue("reason", cleanReason);
            ledger.Parameters.AddWithValue("key", ledgerKey);
            await ledger.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "player.troop_allocation_changed",
            "character", characterId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { troopId = troop, assignmentType = type, assignmentId, quantity, idempotencyKey = key }), ct);
        await transaction.CommitAsync(ct);
        return new AdminTroopAllocationChangeResult(characterId, troop, type, assignmentId, quantity, false);
    }

    public async Task<AdminRewardBundle> CreateRewardBundleAsync(
        Guid actorId, string slug, string displayName, string description,
        IReadOnlyList<AdminRewardBundleEntryInput> entries, string reason,
        CancellationToken ct = default)
    {
        var normalizedSlug = slug?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(normalizedSlug, "^[a-z0-9][a-z0-9_-]{2,63}$"))
            throw new ArgumentException("Bundle slug must be 3–64 lowercase letters, digits, underscores or hyphens.");
        var name = displayName?.Trim() ?? string.Empty;
        if (name.Length is < 3 or > 80) throw new ArgumentException("Bundle name must contain 3–80 characters.");
        var desc = description?.Trim() ?? string.Empty;
        if (desc.Length > 500) throw new ArgumentException("Bundle description is too long.");
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500) throw new ArgumentException("A reason between 5 and 500 characters is required.");
        if (entries is null || entries.Count is < 1 or > 30) throw new ArgumentException("A bundle must contain 1–30 reward entries.");

        var normalized = new List<AdminRewardBundleEntry>();
        foreach (var entry in entries)
        {
            var type = entry.RewardType?.Trim().ToLowerInvariant() ?? string.Empty;
            var resource = entry.ResourceType?.Trim().ToLowerInvariant();
            var item = entry.ItemId?.Trim().ToLowerInvariant();
            var troop = entry.TroopId?.Trim().ToLowerInvariant();
            if (entry.Amount is < 1 or > 1_000_000_000) throw new ArgumentException("Each reward amount must be between 1 and 1,000,000,000.");
            if (type == "resource" && resource is ("food" or "wood" or "stone" or "gold" or "crystals") && item is null && troop is null)
                normalized.Add(new AdminRewardBundleEntry(type, resource, null, null, entry.Amount));
            else if (type == "item" && resource is null && !string.IsNullOrWhiteSpace(item) && troop is null)
                normalized.Add(new AdminRewardBundleEntry(type, null, item, null, entry.Amount));
            else if (type == "troop" && resource is null && item is null && !string.IsNullOrWhiteSpace(troop))
                normalized.Add(new AdminRewardBundleEntry(type, null, null, troop, entry.Amount));
            else throw new ArgumentException("Each reward entry must specify exactly one valid resource, item or troop target.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        foreach (var entry in normalized)
        {
            if (entry.ItemId is not null)
            {
                await using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM item_definitions WHERE id = @id AND is_active = TRUE);", connection, transaction);
                exists.Parameters.AddWithValue("id", entry.ItemId);
                if (!(bool)(await exists.ExecuteScalarAsync(ct) ?? false))
                    throw new ArgumentException($"Active item definition {entry.ItemId} was not found.");
            }
            if (entry.TroopId is not null)
            {
                await using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM troop_definitions WHERE id = @id);", connection, transaction);
                exists.Parameters.AddWithValue("id", entry.TroopId);
                if (!(bool)(await exists.ExecuteScalarAsync(ct) ?? false))
                    throw new ArgumentException($"Troop definition {entry.TroopId} was not found.");
            }
        }
        var bundleId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO admin_reward_bundles(id, slug, display_name, description, created_by)
            VALUES (@id, @slug, @name, @description, @actor);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", bundleId);
            insert.Parameters.AddWithValue("slug", normalizedSlug);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("description", desc);
            insert.Parameters.AddWithValue("actor", actorId);
            await insert.ExecuteNonQueryAsync(ct);
        }
        foreach (var entry in normalized)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO admin_reward_bundle_entries(bundle_id, reward_type, resource_type, item_id, troop_id, amount)
                VALUES (@bundle, @type, @resource, @item, @troop, @amount);
                """, connection, transaction);
            insert.Parameters.AddWithValue("bundle", bundleId);
            insert.Parameters.AddWithValue("type", entry.RewardType);
            insert.Parameters.AddWithValue("resource", (object?)entry.ResourceType ?? DBNull.Value);
            insert.Parameters.AddWithValue("item", (object?)entry.ItemId ?? DBNull.Value);
            insert.Parameters.AddWithValue("troop", (object?)entry.TroopId ?? DBNull.Value);
            insert.Parameters.AddWithValue("amount", entry.Amount);
            await insert.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "admin.reward_bundle_created",
            "reward_bundle", bundleId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { slug = normalizedSlug, entries = normalized }), ct);
        await transaction.CommitAsync(ct);
        return new AdminRewardBundle(bundleId, normalizedSlug, name, desc, true, normalized);
    }

    public async Task<IReadOnlyList<AdminRewardBundle>> GetRewardBundlesAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var bundles = new List<AdminRewardBundle>();
        var ids = new List<Guid>();
        await using (var command = new NpgsqlCommand("""
            SELECT id, slug, display_name, description, is_active
              FROM admin_reward_bundles ORDER BY created_at DESC;
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                ids.Add(reader.GetGuid(0));
                bundles.Add(new AdminRewardBundle(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetBoolean(4),
                    Array.Empty<AdminRewardBundleEntry>()));
            }
        }
        if (ids.Count == 0) return bundles;
        await using var entries = new NpgsqlCommand("""
            SELECT bundle_id, reward_type, resource_type, item_id, troop_id, amount
              FROM admin_reward_bundle_entries WHERE bundle_id = ANY(@ids)
             ORDER BY bundle_id, created_at, id;
            """, connection);
        entries.Parameters.AddWithValue("ids", ids.ToArray());
        var byId = new Dictionary<Guid, List<AdminRewardBundleEntry>>();
        await using (var reader = await entries.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                var id = reader.GetGuid(0);
                if (!byId.TryGetValue(id, out var list)) byId[id] = list = new();
                list.Add(new AdminRewardBundleEntry(reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetInt64(5)));
            }
        }
        return bundles.Select(x => x with { Entries = byId.GetValueOrDefault(x.Id) ?? new() }).ToArray();
    }

    public async Task<AdminRewardBundleGrantResult> GrantRewardBundleAsync(
        Guid actorId, Guid characterId, Guid bundleId, string idempotencyKey, string reason,
        CancellationToken ct = default)
    {
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100) throw new ArgumentException("Idempotency key must contain 8 to 100 characters.");
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500) throw new ArgumentException("A reason between 5 and 500 characters is required.");
        var ledgerKey = $"admin-reward-bundle:{actorId:N}:{characterId:N}:{key}";

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var character = new NpgsqlCommand("""
            SELECT id FROM player_characters WHERE id = @id AND deleted_at IS NULL FOR UPDATE;
            """, connection, transaction))
        {
            character.Parameters.AddWithValue("id", characterId);
            if (await character.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException("Active character not found.");
        }

        await using (var prior = new NpgsqlCommand("""
            SELECT id, bundle_id, character_id, reason FROM admin_reward_bundle_grants WHERE idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var id = reader.GetGuid(0);
                var same = reader.GetGuid(1) == bundleId && reader.GetGuid(2) == characterId && reader.GetString(3) == cleanReason;
                await reader.CloseAsync();
                if (!same) throw new InvalidOperationException("This idempotency key was already used for a different reward bundle grant.");
                await transaction.CommitAsync(ct);
                return new AdminRewardBundleGrantResult(id, bundleId, characterId, true);
            }
        }

        string bundleName;
        await using (var bundle = new NpgsqlCommand("""
            SELECT display_name FROM admin_reward_bundles WHERE id = @id AND is_active = TRUE FOR SHARE;
            """, connection, transaction))
        {
            bundle.Parameters.AddWithValue("id", bundleId);
            bundleName = (string?)await bundle.ExecuteScalarAsync(ct)
                ?? throw new KeyNotFoundException("Active reward bundle not found.");
        }

        var entries = new List<AdminRewardBundleEntry>();
        await using (var command = new NpgsqlCommand("""
            SELECT reward_type, resource_type, item_id, troop_id, amount
              FROM admin_reward_bundle_entries WHERE bundle_id = @id ORDER BY id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("id", bundleId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                entries.Add(new AdminRewardBundleEntry(reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetInt64(4)));
        }
        if (entries.Count == 0) throw new InvalidOperationException("Reward bundle has no entries.");

        var grantId = Guid.NewGuid();
        await using (var grant = new NpgsqlCommand("""
            INSERT INTO admin_reward_bundle_grants(id, bundle_id, character_id, actor_account_id, reason, idempotency_key)
            VALUES (@id, @bundle, @character, @actor, @reason, @key);
            """, connection, transaction))
        {
            grant.Parameters.AddWithValue("id", grantId);
            grant.Parameters.AddWithValue("bundle", bundleId);
            grant.Parameters.AddWithValue("character", characterId);
            grant.Parameters.AddWithValue("actor", actorId);
            grant.Parameters.AddWithValue("reason", cleanReason);
            grant.Parameters.AddWithValue("key", ledgerKey);
            await grant.ExecuteNonQueryAsync(ct);
        }

        foreach (var group in entries.GroupBy(x => (x.RewardType, Target: x.ResourceType ?? x.ItemId ?? x.TroopId!)))
        {
            var amount = group.Aggregate(0L, (sum, entry) => checked(sum + entry.Amount));
            var target = group.Key.Target;
            if (group.Key.RewardType == "resource")
            {
                long current;
                await using (var read = new NpgsqlCommand("""
                    SELECT amount FROM character_resources WHERE character_id = @character AND resource_type = @target FOR UPDATE;
                    """, connection, transaction))
                {
                    read.Parameters.AddWithValue("character", characterId);
                    read.Parameters.AddWithValue("target", target);
                    var value = await read.ExecuteScalarAsync(ct);
                    if (value is null) throw new InvalidOperationException("Character resource wallet is incomplete.");
                    current = (long)value;
                }
                if (current > long.MaxValue - amount) throw new InvalidOperationException("Resource balance would overflow.");
                await using (var update = new NpgsqlCommand("""
                    UPDATE character_resources SET amount = @amount, updated_at = now()
                     WHERE character_id = @character AND resource_type = @target;
                    """, connection, transaction))
                {
                    update.Parameters.AddWithValue("amount", current + amount);
                    update.Parameters.AddWithValue("character", characterId);
                    update.Parameters.AddWithValue("target", target);
                    await update.ExecuteNonQueryAsync(ct);
                }
                await using var ledger = new NpgsqlCommand("""
                    INSERT INTO resource_transactions(character_id, resource_type, delta, reason, reference_id, idempotency_key)
                    VALUES (@character, @target, @amount, @reason, @grant, @key);
                    """, connection, transaction);
                ledger.Parameters.AddWithValue("character", characterId);
                ledger.Parameters.AddWithValue("target", target);
                ledger.Parameters.AddWithValue("amount", amount);
                ledger.Parameters.AddWithValue("reason", "admin_reward_bundle:" + cleanReason);
                ledger.Parameters.AddWithValue("grant", grantId);
                ledger.Parameters.AddWithValue("key", $"{ledgerKey}:resource:{target}");
                await ledger.ExecuteNonQueryAsync(ct);
            }
            else if (group.Key.RewardType == "item")
            {
                long current, maxStack;
                await using (var read = new NpgsqlCommand("""
                    SELECT ci.quantity, d.max_stack FROM character_items ci
                    JOIN item_definitions d ON d.id = ci.item_id AND d.is_active = TRUE
                    WHERE ci.character_id = @character AND ci.item_id = @target FOR UPDATE OF ci;
                    """, connection, transaction))
                {
                    read.Parameters.AddWithValue("character", characterId);
                    read.Parameters.AddWithValue("target", target);
                    await using var reader = await read.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException($"Active item {target} not found for this character.");
                    current = reader.GetInt64(0);
                    maxStack = reader.GetInt64(1);
                }
                if (amount > maxStack - current) throw new InvalidOperationException($"Reward would exceed the stack limit for {target}.");
                await using (var update = new NpgsqlCommand("""
                    UPDATE character_items SET quantity = @quantity, updated_at = now()
                     WHERE character_id = @character AND item_id = @target;
                    """, connection, transaction))
                {
                    update.Parameters.AddWithValue("quantity", current + amount);
                    update.Parameters.AddWithValue("character", characterId);
                    update.Parameters.AddWithValue("target", target);
                    await update.ExecuteNonQueryAsync(ct);
                }
                await using var ledger = new NpgsqlCommand("""
                    INSERT INTO item_transactions(character_id, item_id, delta, reason, reference_id, idempotency_key)
                    VALUES (@character, @target, @amount, @reason, @grant, @key);
                    """, connection, transaction);
                ledger.Parameters.AddWithValue("character", characterId);
                ledger.Parameters.AddWithValue("target", target);
                ledger.Parameters.AddWithValue("amount", amount);
                ledger.Parameters.AddWithValue("reason", "admin_reward_bundle:" + cleanReason);
                ledger.Parameters.AddWithValue("grant", grantId);
                ledger.Parameters.AddWithValue("key", $"{ledgerKey}:item:{target}");
                await ledger.ExecuteNonQueryAsync(ct);
            }
            else
            {
                long current;
                await using (var read = new NpgsqlCommand("""
                    SELECT quantity FROM character_troops WHERE character_id = @character AND troop_id = @target FOR UPDATE;
                    """, connection, transaction))
                {
                    read.Parameters.AddWithValue("character", characterId);
                    read.Parameters.AddWithValue("target", target);
                    var value = await read.ExecuteScalarAsync(ct);
                    if (value is null) throw new KeyNotFoundException($"Troop {target} not found for this character.");
                    current = (long)value;
                }
                if (current > long.MaxValue - amount) throw new InvalidOperationException("Troop quantity would overflow.");
                await using (var update = new NpgsqlCommand("""
                    UPDATE character_troops SET quantity = @quantity, updated_at = now()
                     WHERE character_id = @character AND troop_id = @target;
                    """, connection, transaction))
                {
                    update.Parameters.AddWithValue("quantity", current + amount);
                    update.Parameters.AddWithValue("character", characterId);
                    update.Parameters.AddWithValue("target", target);
                    await update.ExecuteNonQueryAsync(ct);
                }
                await using var ledger = new NpgsqlCommand("""
                    INSERT INTO troop_transactions(character_id, troop_id, delta, reason, reference_id, idempotency_key)
                    VALUES (@character, @target, @amount, @reason, @grant, @key);
                    """, connection, transaction);
                ledger.Parameters.AddWithValue("character", characterId);
                ledger.Parameters.AddWithValue("target", target);
                ledger.Parameters.AddWithValue("amount", amount);
                ledger.Parameters.AddWithValue("reason", "admin_reward_bundle:" + cleanReason);
                ledger.Parameters.AddWithValue("grant", grantId);
                ledger.Parameters.AddWithValue("key", $"{ledgerKey}:troop:{target}");
                await ledger.ExecuteNonQueryAsync(ct);
            }
        }

        await WriteAuditAsync(connection, transaction, actorId, "player.reward_bundle_granted",
            "character", characterId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { bundleId, bundleName, grantId, idempotencyKey = key, entries }), ct);
        await transaction.CommitAsync(ct);
        return new AdminRewardBundleGrantResult(grantId, bundleId, characterId, false);
    }

    public async Task<IReadOnlyList<AdminOwnedUnitProgress>?> GetCharacterImmortalsAsync(
        Guid characterId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using (var exists = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM player_characters WHERE id = @id AND deleted_at IS NULL);
            """, connection))
        {
            exists.Parameters.AddWithValue("id", characterId);
            if (!(bool)(await exists.ExecuteScalarAsync(ct) ?? false)) return null;
        }
        await using var command = new NpgsqlCommand("""
            SELECT ci.id, definition.id, definition.display_name, ci.level, ci.stars, ci.experience
              FROM character_immortals ci
              JOIN immortal_definitions definition ON definition.id = ci.immortal_definition_id
             WHERE ci.character_id = @character_id
             ORDER BY ci.acquired_at, definition.display_name;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        var results = new List<AdminOwnedUnitProgress>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(new AdminOwnedUnitProgress(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt64(5)));
        return results;
    }

    public async Task<IReadOnlyList<AdminOwnedUnitProgress>?> GetCharacterDragonsAsync(
        Guid characterId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using (var exists = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM player_characters WHERE id = @id AND deleted_at IS NULL);
            """, connection))
        {
            exists.Parameters.AddWithValue("id", characterId);
            if (!(bool)(await exists.ExecuteScalarAsync(ct) ?? false)) return null;
        }
        await using var command = new NpgsqlCommand("""
            SELECT cd.id, definition.id, definition.display_name, cd.level, cd.stars, cd.experience
              FROM character_dragons cd
              JOIN dragon_definitions definition ON definition.id = cd.dragon_definition_id
             WHERE cd.character_id = @character_id
             ORDER BY cd.acquired_at, definition.display_name;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        var results = new List<AdminOwnedUnitProgress>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(new AdminOwnedUnitProgress(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt64(5)));
        return results;
    }

    public Task<AdminOwnedUnitProgress> SetImmortalProgressAsync(
        Guid actorId, Guid characterId, Guid immortalId, short level, short stars,
        long experience, string reason, CancellationToken ct = default)
        => SetOwnedUnitProgressAsync(actorId, characterId, immortalId, level, stars,
            experience, reason, "character_immortals", "immortal_definition_id", "immortal",
            ct);

    public Task<AdminOwnedUnitProgress> SetDragonProgressAsync(
        Guid actorId, Guid characterId, Guid dragonId, short level, short stars,
        long experience, string reason, CancellationToken ct = default)
        => SetOwnedUnitProgressAsync(actorId, characterId, dragonId, level, stars,
            experience, reason, "character_dragons", "dragon_definition_id", "dragon",
            ct);

    private async Task<AdminOwnedUnitProgress> SetOwnedUnitProgressAsync(
        Guid actorId, Guid characterId, Guid unitId, short level, short stars,
        long experience, string reason, string tableName, string definitionColumn,
        string unitType, CancellationToken ct)
    {
        if (level is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(level), "Level must be between 1 and 100.");
        if (stars is < 1 or > 6)
            throw new ArgumentOutOfRangeException(nameof(stars), "Stars must be between 1 and 6.");
        if (experience is < 0 or > 1_000_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(experience), "Experience must be between 0 and 1,000,000,000,000.");
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        // Table and column names are selected only by the two fixed internal wrappers above.
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var owner = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            owner.Parameters.AddWithValue("character_id", characterId);
            if (await owner.ExecuteScalarAsync(ct) is null)
                throw new KeyNotFoundException("Active character not found.");
        }

        var sql = $"""
            SELECT unit.id, unit.{definitionColumn}, definition.display_name,
                   unit.level, unit.stars, unit.experience
              FROM {tableName} unit
              JOIN {(unitType == "immortal" ? "immortal_definitions" : "dragon_definitions")} definition
                ON definition.id = unit.{definitionColumn}
             WHERE unit.character_id = @character_id AND unit.id = @unit_id
             FOR UPDATE OF unit;
            """;
        AdminOwnedUnitProgress previous;
        await using (var read = new NpgsqlCommand(sql, connection, transaction))
        {
            read.Parameters.AddWithValue("character_id", characterId);
            read.Parameters.AddWithValue("unit_id", unitId);
            await using var reader = await read.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException($"{unitType} not found for this character.");
            previous = new AdminOwnedUnitProgress(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt64(5));
        }

        var updateSql = $"""
            UPDATE {tableName} SET level = @level, stars = @stars, experience = @experience
             WHERE character_id = @character_id AND id = @unit_id;
            """;
        await using (var update = new NpgsqlCommand(updateSql, connection, transaction))
        {
            update.Parameters.AddWithValue("level", level);
            update.Parameters.AddWithValue("stars", stars);
            update.Parameters.AddWithValue("experience", experience);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("unit_id", unitId);
            await update.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, $"player.{unitType}_progress_changed",
            unitType, unitId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                characterId,
                previous = new { previous.Level, previous.Stars, previous.Experience },
                updated = new { level, stars, experience }
            }), ct);
        await transaction.CommitAsync(ct);
        return previous with { Level = level, Stars = stars, Experience = experience };
    }


    public async Task<IReadOnlyList<AdminDragonCatalogEntry>> GetDragonCatalogAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, display_name, element, base_attack, base_defense, base_health
              FROM dragon_definitions ORDER BY display_name;
            """, connection);
        var results = new List<AdminDragonCatalogEntry>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(new AdminDragonCatalogEntry(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5)));
        return results;
    }

    public async Task<AdminDragonGrantResult> GrantDragonAsync(
        Guid actorId, Guid characterId, string definitionId, string idempotencyKey,
        string reason, CancellationToken ct = default)
    {
        var normalizedId = definitionId?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedId.Length is < 3 or > 64
            || !System.Text.RegularExpressions.Regex.IsMatch(normalizedId, "^[a-z0-9][a-z0-9_-]*$"))
            throw new ArgumentException("Invalid Dragon definition ID.", nameof(definitionId));
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100)
            throw new ArgumentException("Idempotency key must contain 8 to 100 characters.", nameof(idempotencyKey));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));
        var ledgerKey = $"admin-dragon-grant:{actorId:N}:{characterId:N}:{key}";

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var owner = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            owner.Parameters.AddWithValue("character_id", characterId);
            if (await owner.ExecuteScalarAsync(ct) is null)
                throw new KeyNotFoundException("Active character not found.");
        }

        await using (var prior = new NpgsqlCommand("""
            SELECT g.character_id, g.dragon_id, g.dragon_definition_id,
                   definition.display_name, g.reason
              FROM admin_dragon_grants g
              JOIN dragon_definitions definition ON definition.id = g.dragon_definition_id
             WHERE g.idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId
                    && reader.GetString(2) == normalizedId
                    && reader.GetString(4) == cleanReason;
                var result = new AdminDragonGrantResult(reader.GetGuid(0), reader.GetGuid(1),
                    reader.GetString(2), reader.GetString(3), true);
                await reader.CloseAsync();
                if (!same)
                    throw new InvalidOperationException("This idempotency key was already used for a different Dragon grant.");
                await transaction.CommitAsync(ct);
                return result;
            }
        }

        string dragonName;
        await using (var definition = new NpgsqlCommand("""
            SELECT display_name FROM dragon_definitions WHERE id = @id;
            """, connection, transaction))
        {
            definition.Parameters.AddWithValue("id", normalizedId);
            dragonName = (string)(await definition.ExecuteScalarAsync(ct)
                ?? throw new KeyNotFoundException("Dragon definition not found."));
        }

        Guid dragonId;
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO character_dragons(character_id, dragon_definition_id)
            VALUES (@character_id, @definition_id)
            RETURNING id;
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("definition_id", normalizedId);
            dragonId = (Guid)(await insert.ExecuteScalarAsync(ct)
                ?? throw new InvalidOperationException("Dragon grant returned no unit ID."));
        }
        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO admin_dragon_grants
                (character_id, dragon_id, dragon_definition_id, granted_by, reason, idempotency_key)
            VALUES (@character_id, @dragon_id, @definition_id, @actor, @reason, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("dragon_id", dragonId);
            ledger.Parameters.AddWithValue("definition_id", normalizedId);
            ledger.Parameters.AddWithValue("actor", actorId);
            ledger.Parameters.AddWithValue("reason", cleanReason);
            ledger.Parameters.AddWithValue("key", ledgerKey);
            await ledger.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "player.dragon_granted",
            "dragon", dragonId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { characterId, definitionId = normalizedId, idempotencyKey = key }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminDragonGrantResult(characterId, dragonId, normalizedId, dragonName);
    }


    public async Task<IReadOnlyList<AdminImmortalCatalogEntry>> GetImmortalCatalogAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, display_name, role, rarity, element, base_attack, base_defense, base_health
              FROM immortal_definitions ORDER BY display_name;
            """, connection);
        var results = new List<AdminImmortalCatalogEntry>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(new AdminImmortalCatalogEntry(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7)));
        return results;
    }

    public async Task<AdminImmortalGrantResult> GrantImmortalAsync(
        Guid actorId, Guid characterId, string definitionId, string idempotencyKey,
        string reason, CancellationToken ct = default)
    {
        var normalizedId = definitionId?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedId.Length is < 3 or > 64
            || !System.Text.RegularExpressions.Regex.IsMatch(normalizedId, "^[a-z0-9][a-z0-9_-]*$"))
            throw new ArgumentException("Invalid Immortal definition ID.", nameof(definitionId));
        var key = idempotencyKey?.Trim() ?? string.Empty;
        if (key.Length is < 8 or > 100)
            throw new ArgumentException("Idempotency key must contain 8 to 100 characters.", nameof(idempotencyKey));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));
        var ledgerKey = $"admin-immortal-grant:{actorId:N}:{characterId:N}:{key}";

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var owner = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            owner.Parameters.AddWithValue("character_id", characterId);
            if (await owner.ExecuteScalarAsync(ct) is null)
                throw new KeyNotFoundException("Active character not found.");
        }

        await using (var prior = new NpgsqlCommand("""
            SELECT g.character_id, g.immortal_id, g.immortal_definition_id,
                   definition.display_name, g.reason
              FROM admin_immortal_grants g
              JOIN immortal_definitions definition ON definition.id = g.immortal_definition_id
             WHERE g.idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", ledgerKey);
            await using var reader = await prior.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var same = reader.GetGuid(0) == characterId
                    && reader.GetString(2) == normalizedId
                    && reader.GetString(4) == cleanReason;
                var result = new AdminImmortalGrantResult(reader.GetGuid(0), reader.GetGuid(1),
                    reader.GetString(2), reader.GetString(3), true);
                await reader.CloseAsync();
                if (!same)
                    throw new InvalidOperationException("This idempotency key was already used for a different Immortal grant.");
                await transaction.CommitAsync(ct);
                return result;
            }
        }

        string immortalName;
        await using (var definition = new NpgsqlCommand(
            "SELECT display_name FROM immortal_definitions WHERE id = @id;", connection, transaction))
        {
            definition.Parameters.AddWithValue("id", normalizedId);
            immortalName = (string)(await definition.ExecuteScalarAsync(ct)
                ?? throw new KeyNotFoundException("Immortal definition not found."));
        }

        Guid immortalId;
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO character_immortals(character_id, immortal_definition_id)
            VALUES (@character_id, @definition_id)
            RETURNING id;
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("definition_id", normalizedId);
            immortalId = (Guid)(await insert.ExecuteScalarAsync(ct)
                ?? throw new InvalidOperationException("Immortal grant returned no unit ID."));
        }
        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO admin_immortal_grants
                (character_id, immortal_id, immortal_definition_id, granted_by, reason, idempotency_key)
            VALUES (@character_id, @immortal_id, @definition_id, @actor, @reason, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("immortal_id", immortalId);
            ledger.Parameters.AddWithValue("definition_id", normalizedId);
            ledger.Parameters.AddWithValue("actor", actorId);
            ledger.Parameters.AddWithValue("reason", cleanReason);
            ledger.Parameters.AddWithValue("key", ledgerKey);
            await ledger.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "player.immortal_granted",
            "immortal", immortalId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { characterId, definitionId = normalizedId, idempotencyKey = key }),
            ct);
        await transaction.CommitAsync(ct);
        return new AdminImmortalGrantResult(characterId, immortalId, normalizedId, immortalName);
    }



    public async Task<IReadOnlyList<AdminGameEvent>> GetGameEventsAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, slug, display_name, description, event_type, status,
                   starts_at, ends_at, created_at
              FROM game_events ORDER BY starts_at DESC, created_at DESC;
            """, connection);
        var events = new List<AdminGameEvent>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            events.Add(new AdminGameEvent(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.GetString(5), reader.GetFieldValue<DateTimeOffset>(6),
                reader.GetFieldValue<DateTimeOffset>(7), reader.GetFieldValue<DateTimeOffset>(8)));
        return events;
    }

    public async Task<AdminGameEvent> CreateGameEventAsync(
        Guid actorId, string slug, string displayName, string description, string eventType,
        DateTimeOffset startsAt, DateTimeOffset endsAt, string reason, CancellationToken ct = default)
    {
        var normalizedSlug = slug?.Trim().ToLowerInvariant() ?? string.Empty;
        var name = displayName?.Trim() ?? string.Empty;
        var details = description?.Trim() ?? string.Empty;
        var type = eventType?.Trim().ToLowerInvariant() ?? string.Empty;
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(normalizedSlug, "^[a-z0-9][a-z0-9-]{2,63}$"))
            throw new ArgumentException("Event slug must contain 3–64 lowercase letters, digits or hyphens.", nameof(slug));
        if (name.Length is < 3 or > 100)
            throw new ArgumentException("Event name must contain 3–100 characters.", nameof(displayName));
        if (details.Length > 2000)
            throw new ArgumentException("Event description cannot exceed 2,000 characters.", nameof(description));
        if (type is not ("login" or "resource_rush" or "monster_hunt" or "kingdom_war" or "custom"))
            throw new ArgumentException("Unsupported event type.", nameof(eventType));
        if (startsAt <= DateTimeOffset.UtcNow || endsAt <= startsAt)
            throw new ArgumentException("Event must start in the future and end after it starts.", nameof(startsAt));
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        Guid eventId;
        DateTimeOffset createdAt;
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO game_events(slug, display_name, description, event_type, status,
                starts_at, ends_at, created_by, updated_by)
            VALUES (@slug, @name, @description, @type, 'draft',
                @starts_at, @ends_at, @actor, @actor)
            RETURNING id, created_at;
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("slug", normalizedSlug);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("description", details);
            insert.Parameters.AddWithValue("type", type);
            insert.Parameters.AddWithValue("starts_at", startsAt);
            insert.Parameters.AddWithValue("ends_at", endsAt);
            insert.Parameters.AddWithValue("actor", actorId);
            await using var reader = await insert.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new InvalidOperationException("Event creation returned no row.");
            eventId = reader.GetGuid(0);
            createdAt = reader.GetFieldValue<DateTimeOffset>(1);
        }
        await WriteAuditAsync(connection, transaction, actorId, "event.created",
            "event", eventId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { slug = normalizedSlug, displayName = name, eventType = type, startsAt, endsAt }), ct);
        await transaction.CommitAsync(ct);
        return new AdminGameEvent(eventId, normalizedSlug, name, details, type, "draft", startsAt, endsAt, createdAt);
    }

    public async Task<AdminGameEvent> UpdateGameEventAsync(
        Guid actorId, Guid eventId, string status, DateTimeOffset startsAt,
        DateTimeOffset endsAt, string reason, CancellationToken ct = default)
    {
        var nextStatus = status?.Trim().ToLowerInvariant() ?? string.Empty;
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (nextStatus is not ("draft" or "scheduled" or "active" or "ended" or "cancelled"))
            throw new ArgumentException("Unsupported event status.", nameof(status));
        if (endsAt <= startsAt)
            throw new ArgumentException("Event end must be after its start.", nameof(endsAt));
        if (nextStatus == "scheduled" && startsAt <= DateTimeOffset.UtcNow)
            throw new ArgumentException("A scheduled event must start in the future.", nameof(startsAt));
        if (nextStatus == "active" && startsAt > DateTimeOffset.UtcNow)
            throw new ArgumentException("An event cannot be activated before its start time.", nameof(startsAt));
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        string slug, name, description, eventType, currentStatus;
        DateTimeOffset createdAt;
        await using (var read = new NpgsqlCommand("""
            SELECT slug, display_name, description, event_type, status, created_at
              FROM game_events WHERE id = @id FOR UPDATE;
            """, connection, transaction))
        {
            read.Parameters.AddWithValue("id", eventId);
            await using var reader = await read.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Event not found.");
            slug = reader.GetString(0);
            name = reader.GetString(1);
            description = reader.GetString(2);
            eventType = reader.GetString(3);
            currentStatus = reader.GetString(4);
            createdAt = reader.GetFieldValue<DateTimeOffset>(5);
        }
        var allowed = currentStatus switch
        {
            "draft" => nextStatus is "draft" or "scheduled" or "cancelled",
            "scheduled" => nextStatus is "scheduled" or "active" or "cancelled",
            "active" => nextStatus is "active" or "ended" or "cancelled",
            _ => false
        };
        if (!allowed)
            throw new InvalidOperationException($"Event cannot transition from {currentStatus} to {nextStatus}.");

        await using (var update = new NpgsqlCommand("""
            UPDATE game_events SET status = @status, starts_at = @starts_at, ends_at = @ends_at,
                   updated_by = @actor, updated_at = now()
             WHERE id = @id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("status", nextStatus);
            update.Parameters.AddWithValue("starts_at", startsAt);
            update.Parameters.AddWithValue("ends_at", endsAt);
            update.Parameters.AddWithValue("actor", actorId);
            update.Parameters.AddWithValue("id", eventId);
            await update.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "event.updated",
            "event", eventId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { previousStatus = currentStatus, newStatus = nextStatus, startsAt, endsAt }), ct);
        await transaction.CommitAsync(ct);
        return new AdminGameEvent(eventId, slug, name, description, eventType, nextStatus, startsAt, endsAt, createdAt);
    }

    public async Task<IReadOnlyList<AdminRealmSummary>> GetRealmsAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT r.id, r.slug, r.display_name, r.status, r.created_at,
                   count(pc.id) FILTER (WHERE pc.deleted_at IS NULL)::int AS active_characters
              FROM realms r
              LEFT JOIN player_characters pc ON pc.realm_id = r.id
             GROUP BY r.id, r.slug, r.display_name, r.status, r.created_at
             ORDER BY r.created_at DESC;
            """, connection);
        var results = new List<AdminRealmSummary>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(new AdminRealmSummary(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3), reader.GetFieldValue<DateTimeOffset>(4),
                reader.GetInt32(5)));
        return results;
    }

    public async Task<AdminRealmSummary> CreateRealmAsync(
        Guid actorId, string slug, string displayName, string reason, CancellationToken ct = default)
    {
        var normalizedSlug = slug?.Trim().ToLowerInvariant() ?? string.Empty;
        var name = displayName?.Trim() ?? string.Empty;
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(normalizedSlug, "^[a-z0-9][a-z0-9-]{2,31}$"))
            throw new ArgumentException("Realm slug must be 3-32 lowercase letters, digits or hyphens.", nameof(slug));
        if (name.Length is < 3 or > 80)
            throw new ArgumentException("Realm display name must contain 3-80 characters.", nameof(displayName));
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        Guid realmId;
        DateTimeOffset createdAt;
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO realms(slug, display_name, status)
            VALUES (@slug, @name, 'planned')
            RETURNING id, created_at;
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("slug", normalizedSlug);
            insert.Parameters.AddWithValue("name", name);
            await using var reader = await insert.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new InvalidOperationException("Realm creation returned no row.");
            realmId = reader.GetGuid(0);
            createdAt = reader.GetFieldValue<DateTimeOffset>(1);
        }
        await WriteAuditAsync(connection, transaction, actorId, "realm.created",
            "realm", realmId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { slug = normalizedSlug, displayName = name, status = "planned" }), ct);
        await transaction.CommitAsync(ct);
        return new AdminRealmSummary(realmId, normalizedSlug, name, "planned", createdAt, 0);
    }

    public async Task<AdminRealmSummary> SetRealmStatusAsync(
        Guid actorId, Guid realmId, string status, string reason, CancellationToken ct = default)
    {
        var normalizedStatus = status?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedStatus is not ("planned" or "open" or "maintenance" or "closed"))
            throw new ArgumentException("Unsupported realm status.", nameof(status));
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.", nameof(reason));

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var realmLifecycleLock = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(731904222);", connection, transaction))
            await realmLifecycleLock.ExecuteNonQueryAsync(ct);
        string currentStatus, slug, name;
        DateTimeOffset createdAt;
        int activeCharacters;
        await using (var read = new NpgsqlCommand("""
            SELECT status, slug, display_name, created_at
              FROM realms WHERE id = @id
             FOR UPDATE;
            """, connection, transaction))
        {
            read.Parameters.AddWithValue("id", realmId);
            await using var reader = await read.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new KeyNotFoundException("Realm not found.");
            currentStatus = reader.GetString(0);
            slug = reader.GetString(1);
            name = reader.GetString(2);
            createdAt = reader.GetFieldValue<DateTimeOffset>(3);
        }

        await using (var countCharacters = new NpgsqlCommand("""
            SELECT count(*)::int FROM player_characters
             WHERE realm_id = @id AND deleted_at IS NULL;
            """, connection, transaction))
        {
            countCharacters.Parameters.AddWithValue("id", realmId);
            activeCharacters = Convert.ToInt32(await countCharacters.ExecuteScalarAsync(ct));
        }

        if (currentStatus == "closed")
            throw new InvalidOperationException("A closed realm cannot be reopened through this endpoint.");
        if (currentStatus == normalizedStatus)
            throw new InvalidOperationException("Realm already has this status.");
        if (normalizedStatus == "closed" && activeCharacters > 0)
            throw new InvalidOperationException("A realm with active characters cannot be closed before a migration/merge process exists.");
        if (currentStatus == "open" && normalizedStatus != "open")
        {
            await using var openCount = new NpgsqlCommand(
                "SELECT count(*) FROM realms WHERE status = 'open';", connection, transaction);
            if (Convert.ToInt32(await openCount.ExecuteScalarAsync(ct)) <= 1)
                throw new InvalidOperationException("The last open realm cannot be taken offline.");
        }

        await using (var update = new NpgsqlCommand(
            "UPDATE realms SET status = @status WHERE id = @id;", connection, transaction))
        {
            update.Parameters.AddWithValue("status", normalizedStatus);
            update.Parameters.AddWithValue("id", realmId);
            await update.ExecuteNonQueryAsync(ct);
        }
        await WriteAuditAsync(connection, transaction, actorId, "realm.status_changed",
            "realm", realmId.ToString(), cleanReason,
            System.Text.Json.JsonSerializer.Serialize(new { previousStatus = currentStatus, newStatus = normalizedStatus }), ct);
        await transaction.CommitAsync(ct);
        return new AdminRealmSummary(realmId, slug, name, normalizedStatus, createdAt, activeCharacters);
    }



    public async Task<AdminMaintenanceState> GetMaintenanceStateAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT enabled, message, updated_by, updated_at
              FROM global_maintenance_settings WHERE singleton_id = 1;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            throw new InvalidOperationException("Global maintenance settings row is missing.");
        return new AdminMaintenanceState(reader.GetBoolean(0), reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.GetFieldValue<DateTimeOffset>(3));
    }

    public async Task<AdminMaintenanceState> SetMaintenanceStateAsync(
        Guid actorId, bool enabled, string message, string reason, CancellationToken ct = default)
    {
        var cleanMessage = message?.Trim() ?? string.Empty;
        if (cleanMessage.Length is < 3 or > 300)
            throw new ArgumentException("Maintenance message must contain 3–300 characters.");
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length is < 5 or > 500)
            throw new ArgumentException("A reason between 5 and 500 characters is required.");

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var update = new NpgsqlCommand("""
            UPDATE global_maintenance_settings
               SET enabled = @enabled, message = @message, updated_by = @actor, updated_at = now()
             WHERE singleton_id = 1
            RETURNING enabled, message, updated_by, updated_at;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("enabled", enabled);
            update.Parameters.AddWithValue("message", cleanMessage);
            update.Parameters.AddWithValue("actor", actorId);
            await using var reader = await update.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new InvalidOperationException("Global maintenance settings row is missing.");
            var state = new AdminMaintenanceState(reader.GetBoolean(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.GetFieldValue<DateTimeOffset>(3));
            await reader.CloseAsync();
            await WriteAuditAsync(connection, transaction, actorId,
                enabled ? "game.maintenance_enabled" : "game.maintenance_disabled",
                "game", "global", cleanReason,
                System.Text.Json.JsonSerializer.Serialize(new { enabled, message = cleanMessage }), ct);
            await transaction.CommitAsync(ct);
            return state;
        }
    }

    public async Task<AdminAnalyticsSnapshot> GetAnalyticsSnapshotAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT
                (SELECT count(*) FROM accounts),
                (SELECT count(*) FROM accounts WHERE status = 'active'),
                (SELECT count(*) FROM player_characters WHERE deleted_at IS NULL),
                (SELECT count(*) FROM realms WHERE status = 'open'),
                (SELECT count(*) FROM realm_chat_messages WHERE created_at >= now() - interval '24 hours'),
                (SELECT count(*) FROM admin_audit_log WHERE created_at >= now() - interval '24 hours'),
                now();
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            throw new InvalidOperationException("Analytics snapshot query returned no result.");
        return new AdminAnalyticsSnapshot(reader.GetInt64(0), reader.GetInt64(1),
            reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5),
            reader.GetFieldValue<DateTimeOffset>(6));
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
