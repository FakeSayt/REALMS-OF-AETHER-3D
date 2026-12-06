using Npgsql;
using Realms.Core.Buildings;
using Realms.Core.Economy;

namespace Realms.Infrastructure.Economy;

public sealed record ResourceBalances(long Food, long Wood, long Stone, long Gold, long Crystals);
public sealed record BuildingState(string Id, string Name, short Level, short RequiredCastleLevel);
public sealed record ConstructionState(Guid Id, string BuildingId, short TargetLevel, short QueueSlot, DateTimeOffset CompletesAt);
public sealed record CastleState(
    Guid CharacterId,
    short CastleLevel,
    ResourceBalances Resources,
    IReadOnlyList<BuildingState> Buildings,
    IReadOnlyList<ConstructionState> Construction,
    DateTimeOffset ProductionCalculatedAt);
public sealed record UpgradeStarted(
    Guid QueueId,
    string BuildingId,
    short TargetLevel,
    short QueueSlot,
    ResourceCost Cost,
    DateTimeOffset CompletesAt,
    bool AlreadyProcessed = false);

public sealed class EconomyRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class CastleEconomyService(NpgsqlDataSource dataSource)
{
    private static readonly string[] ResourceNames = ["food", "wood", "stone", "gold"];
    private const int MaxConstructionQueues = 3;

    public async Task<CastleState?> GetStateAsync(
        Guid accountId, Guid characterId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var castleLevel = await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken);
        if (castleLevel is null)
            return null;

        var now = DateTimeOffset.UtcNow;
        // Accrue against the building levels that were active during the elapsed interval;
        // only then apply completions, avoiding retroactive production from a new building.
        await AccrueProductionAsync(connection, transaction, characterId, now, cancellationToken);
        await CompleteDueConstructionAsync(connection, transaction, characterId, now, cancellationToken);

        var resources = await ReadResourcesAsync(connection, transaction, characterId, cancellationToken);
        var buildings = new List<BuildingState>();
        await using (var command = new NpgsqlCommand("""
            SELECT d.id, d.display_name, b.level, d.required_castle_level
              FROM character_buildings b
              JOIN building_definitions d ON d.id = b.building_id
             WHERE b.character_id = @character_id
             ORDER BY d.slot_index;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                buildings.Add(new BuildingState(reader.GetString(0), reader.GetString(1),
                    reader.GetInt16(2), reader.GetInt16(3)));
        }

        var construction = await ReadConstructionAsync(connection, transaction, characterId, cancellationToken);
        var (actualCastleLevel, calculatedAt) = await ReadCastleAndProductionTimeAsync(
            connection, transaction, characterId, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new CastleState(characterId, actualCastleLevel, resources, buildings, construction, calculatedAt);
    }

    public async Task<UpgradeStarted> StartUpgradeAsync(
        Guid accountId,
        Guid characterId,
        string buildingId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedBuildingId = buildingId?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedBuildingId) || normalizedBuildingId.Length > 64)
            throw new EconomyRequestException("invalid_building", "Select a valid building.");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128)
            throw new EconomyRequestException("invalid_idempotency_key", "A unique command key of 8–128 characters is required.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var castleLevel = await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken)
            ?? throw new EconomyRequestException("character_not_found", "Character was not found.");

        // Idempotency is scoped to the character; the ledger key itself is globally unique.
        var scopedIdempotencyKey = $"{characterId:N}:{idempotencyKey}";

        // Replaying the same command returns its original result, even if it has completed.
        var prior = await FindPriorCommandAsync(connection, transaction, characterId, scopedIdempotencyKey, cancellationToken);
        if (prior is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return prior with { AlreadyProcessed = true };
        }

        var now = DateTimeOffset.UtcNow;
        await AccrueProductionAsync(connection, transaction, characterId, now, cancellationToken);
        await CompleteDueConstructionAsync(connection, transaction, characterId, now, cancellationToken);
        castleLevel = (await ReadCastleAndProductionTimeAsync(
            connection, transaction, characterId, cancellationToken)).CastleLevel;

        short currentLevel;
        short requiredCastleLevel;
        await using (var command = new NpgsqlCommand("""
            SELECT b.level, d.required_castle_level
              FROM character_buildings b
              JOIN building_definitions d ON d.id = b.building_id
             WHERE b.character_id = @character_id AND b.building_id = @building_id
             FOR UPDATE OF b;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("building_id", normalizedBuildingId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new EconomyRequestException("building_not_found", "This building does not exist for the character.");
            currentLevel = reader.GetInt16(0);
            requiredCastleLevel = reader.GetInt16(1);
        }

        if (castleLevel < requiredCastleLevel)
            throw new EconomyRequestException("castle_requirement", $"This building requires Castle level {requiredCastleLevel}.");
        if (currentLevel >= 50)
            throw new EconomyRequestException("building_max_level", "This building is already at maximum level.");
        var targetLevel = currentLevel + 1;
        var isMainCastle = normalizedBuildingId == "main_castle";
        if (targetLevel > (isMainCastle ? castleLevel + 1 : castleLevel))
            throw new EconomyRequestException("castle_level_cap", "Upgrade the Main Castle before upgrading this building further.");

        var quote = BuildingUpgradeCalculator.Calculate(
            currentLevel, 50, new ResourceCost(100, 100, 50, 25), TimeSpan.FromSeconds(30));
        var wallet = await ReadWalletAsync(connection, transaction, characterId, cancellationToken);
        ResourceWallet afterSpend;
        try { afterSpend = quote.Cost.ApplyTo(wallet); }
        catch (InvalidOperationException exception)
        {
            throw new EconomyRequestException("insufficient_resources", exception.Message);
        }

        var queueSlot = await FindFreeQueueSlotAsync(connection, transaction, characterId, cancellationToken);
        if (queueSlot is null)
            throw new EconomyRequestException("construction_queues_full", "All 3 construction queues are currently occupied.");

        await PersistSpendAsync(connection, transaction, characterId, wallet, afterSpend,
            quote.Cost, scopedIdempotencyKey, cancellationToken);

        var queueId = Guid.NewGuid();
        var completesAt = now.Add(quote.Duration);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO construction_queue
                (id, character_id, building_id, queue_slot, target_level, started_at,
                 completes_at, food_cost, wood_cost, stone_cost, gold_cost, command_idempotency_key)
            VALUES
                (@id, @character_id, @building_id, @queue_slot, @target_level, @started_at,
                 @completes_at, @food, @wood, @stone, @gold, @idempotency_key);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", queueId);
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("building_id", normalizedBuildingId);
            insert.Parameters.AddWithValue("queue_slot", queueSlot.Value);
            insert.Parameters.AddWithValue("target_level", targetLevel);
            insert.Parameters.AddWithValue("started_at", now);
            insert.Parameters.AddWithValue("completes_at", completesAt);
            insert.Parameters.AddWithValue("food", quote.Cost.Food);
            insert.Parameters.AddWithValue("wood", quote.Cost.Wood);
            insert.Parameters.AddWithValue("stone", quote.Cost.Stone);
            insert.Parameters.AddWithValue("gold", quote.Cost.Gold);
            insert.Parameters.AddWithValue("idempotency_key", scopedIdempotencyKey);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new UpgradeStarted(queueId, normalizedBuildingId, (short)targetLevel,
            (short)queueSlot.Value, quote.Cost, completesAt);
    }

    private static async Task<short?> LockOwnedCharacterAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid accountId, Guid characterId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT castle_level FROM player_characters
             WHERE id = @character_id AND account_id = @account_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("account_id", accountId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is short level ? level : null;
    }

    private static async Task CompleteDueConstructionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var due = new List<(Guid Id, string BuildingId, short From, short To, string Key)>();
        await using (var command = new NpgsqlCommand("""
            SELECT q.id, q.building_id, b.level, q.target_level, q.command_idempotency_key
              FROM construction_queue q
              JOIN character_buildings b
                ON b.character_id = q.character_id AND b.building_id = q.building_id
             WHERE q.character_id = @character_id AND q.completes_at <= @now
             ORDER BY q.completes_at
             FOR UPDATE OF q, b;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("now", now);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                due.Add((reader.GetGuid(0), reader.GetString(1), reader.GetInt16(2),
                    reader.GetInt16(3), reader.GetString(4)));
        }

        foreach (var item in due)
        {
            await using (var update = new NpgsqlCommand("""
                UPDATE character_buildings SET level = @level, updated_at = @now
                 WHERE character_id = @character_id AND building_id = @building_id;
                """, connection, transaction))
            {
                update.Parameters.AddWithValue("level", item.To);
                update.Parameters.AddWithValue("now", now);
                update.Parameters.AddWithValue("character_id", characterId);
                update.Parameters.AddWithValue("building_id", item.BuildingId);
                await update.ExecuteNonQueryAsync(cancellationToken);
            }

            if (item.BuildingId == "main_castle")
            {
                await using var updateCastle = new NpgsqlCommand("""
                    UPDATE player_characters SET castle_level = @level
                     WHERE id = @character_id;
                    """, connection, transaction);
                updateCastle.Parameters.AddWithValue("level", item.To);
                updateCastle.Parameters.AddWithValue("character_id", characterId);
                await updateCastle.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var history = new NpgsqlCommand("""
                INSERT INTO building_upgrade_history
                    (character_id, building_id, from_level, to_level, completed_at, command_idempotency_key)
                VALUES (@character_id, @building_id, @from_level, @to_level, @now, @key);
                """, connection, transaction))
            {
                history.Parameters.AddWithValue("character_id", characterId);
                history.Parameters.AddWithValue("building_id", item.BuildingId);
                history.Parameters.AddWithValue("from_level", item.From);
                history.Parameters.AddWithValue("to_level", item.To);
                history.Parameters.AddWithValue("now", now);
                history.Parameters.AddWithValue("key", item.Key);
                await history.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var delete = new NpgsqlCommand(
                "DELETE FROM construction_queue WHERE id = @id;", connection, transaction);
            delete.Parameters.AddWithValue("id", item.Id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task AccrueProductionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        DateTimeOffset lastCalculated;
        decimal foodRemainder, woodRemainder, stoneRemainder, goldRemainder;
        await using (var command = new NpgsqlCommand("""
            SELECT last_calculated_at, food_remainder, wood_remainder, stone_remainder, gold_remainder
              FROM character_production_state
             WHERE character_id = @character_id
             FOR UPDATE;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Character production cursor is missing; apply migration 0007.");
            lastCalculated = reader.GetFieldValue<DateTimeOffset>(0);
            foodRemainder = reader.GetDecimal(1);
            woodRemainder = reader.GetDecimal(2);
            stoneRemainder = reader.GetDecimal(3);
            goldRemainder = reader.GetDecimal(4);
        }

        var levels = new Dictionary<string, int>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand("""
            SELECT building_id, level FROM character_buildings WHERE character_id = @character_id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                levels[reader.GetString(0)] = reader.GetInt16(1);
        }

        var warehouseLevel = Math.Max(1, levels.GetValueOrDefault("warehouse", 0));
        short capHours;
        await using (var command = new NpgsqlCommand("""
            SELECT offline_hours FROM warehouse_offline_caps
             WHERE @level BETWEEN min_warehouse_level AND max_warehouse_level;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("level", warehouseLevel);
            capHours = (short)(await command.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("Warehouse offline cap configuration is missing."));
        }

        var production = ProductionCalculator.Calculate(
            now - lastCalculated, TimeSpan.FromHours(capHours),
            120m * levels.GetValueOrDefault("farm", 0),
            60m * levels.GetValueOrDefault("sawmill", 0),
            40m * levels.GetValueOrDefault("quarry", 0),
            20m * levels.GetValueOrDefault("gold_mine", 0),
            foodRemainder, woodRemainder, stoneRemainder, goldRemainder);

        var amounts = new[] { production.Food, production.Wood, production.Stone, production.Gold };
        for (var index = 0; index < ResourceNames.Length; index++)
        {
            var amount = amounts[index];
            if (amount <= 0) continue;
            await using var update = new NpgsqlCommand("""
                UPDATE character_resources
                   SET amount = amount + @amount, updated_at = @now
                 WHERE character_id = @character_id AND resource_type = @resource;
                """, connection, transaction);
            update.Parameters.AddWithValue("amount", amount);
            update.Parameters.AddWithValue("now", now);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("resource", ResourceNames[index]);
            await update.ExecuteNonQueryAsync(cancellationToken);

            await using var ledger = new NpgsqlCommand("""
                INSERT INTO resource_transactions
                    (character_id, resource_type, delta, reason, idempotency_key)
                VALUES (@character_id, @resource, @delta, 'building_production', @key);
                """, connection, transaction);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource", ResourceNames[index]);
            ledger.Parameters.AddWithValue("delta", amount);
            ledger.Parameters.AddWithValue("key", $"production:{Guid.NewGuid():N}");
            await ledger.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var save = new NpgsqlCommand("""
            UPDATE character_production_state
               SET last_calculated_at = @now,
                   food_remainder = @food, wood_remainder = @wood,
                   stone_remainder = @stone, gold_remainder = @gold,
                   updated_at = @now
             WHERE character_id = @character_id;
            """, connection, transaction);
        save.Parameters.AddWithValue("now", now);
        save.Parameters.AddWithValue("food", production.FoodRemainder);
        save.Parameters.AddWithValue("wood", production.WoodRemainder);
        save.Parameters.AddWithValue("stone", production.StoneRemainder);
        save.Parameters.AddWithValue("gold", production.GoldRemainder);
        save.Parameters.AddWithValue("character_id", characterId);
        await save.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<ResourceBalances> ReadResourcesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var command = new NpgsqlCommand("""
            SELECT resource_type, amount FROM character_resources WHERE character_id = @character_id;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            values[reader.GetString(0)] = reader.GetInt64(1);
        return new ResourceBalances(values.GetValueOrDefault("food"), values.GetValueOrDefault("wood"),
            values.GetValueOrDefault("stone"), values.GetValueOrDefault("gold"), values.GetValueOrDefault("crystals"));
    }

    private static async Task<ResourceWallet> ReadWalletAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, CancellationToken cancellationToken)
    {
        var values = await ReadResourcesAsync(connection, transaction, characterId, cancellationToken);
        return new ResourceWallet(values.Food, values.Wood, values.Stone, values.Gold, values.Crystals);
    }

    private static async Task PersistSpendAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid characterId,
        ResourceWallet before, ResourceWallet after, ResourceCost cost, string key,
        CancellationToken cancellationToken)
    {
        var entries = new[]
        {
            (Name: "food", Old: before.Food, New: after.Food, Cost: cost.Food),
            (Name: "wood", Old: before.Wood, New: after.Wood, Cost: cost.Wood),
            (Name: "stone", Old: before.Stone, New: after.Stone, Cost: cost.Stone),
            (Name: "gold", Old: before.Gold, New: after.Gold, Cost: cost.Gold)
        };
        foreach (var entry in entries)
        {
            if (entry.Cost == 0) continue;
            await using var update = new NpgsqlCommand("""
                UPDATE character_resources SET amount = @amount, updated_at = now()
                 WHERE character_id = @character_id AND resource_type = @resource;
                """, connection, transaction);
            update.Parameters.AddWithValue("amount", entry.New);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("resource", entry.Name);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException($"Resource balance row '{entry.Name}' is missing.");

            await using var ledger = new NpgsqlCommand("""
                INSERT INTO resource_transactions
                    (character_id, resource_type, delta, reason, idempotency_key)
                VALUES (@character_id, @resource, @delta, 'building_upgrade', @key);
                """, connection, transaction);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource", entry.Name);
            ledger.Parameters.AddWithValue("delta", -entry.Cost);
            ledger.Parameters.AddWithValue("key", $"upgrade:{key}:{entry.Name}");
            await ledger.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task<int?> FindFreeQueueSlotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT candidate.slot FROM generate_series(1, 3) AS candidate(slot)
             WHERE NOT EXISTS (
                 SELECT 1 FROM construction_queue
                  WHERE character_id = @character_id AND queue_slot = candidate.slot)
             ORDER BY candidate.slot LIMIT 1;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int slot ? slot : null;
    }

    private static async Task<UpgradeStarted?> FindPriorCommandAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, string key, CancellationToken cancellationToken)
    {
        await using (var command = new NpgsqlCommand("""
            SELECT id, building_id, target_level, queue_slot, food_cost, wood_cost, stone_cost, gold_cost, completes_at
              FROM construction_queue
             WHERE character_id = @character_id AND command_idempotency_key = @key
            UNION ALL
            SELECT NULL::uuid, building_id, to_level, 0::smallint, 0::bigint, 0::bigint, 0::bigint, 0::bigint, completed_at
              FROM building_upgrade_history
             WHERE character_id = @character_id AND command_idempotency_key = @key
            LIMIT 1;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("key", key);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
                return new UpgradeStarted(reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0),
                    reader.GetString(1), reader.GetInt16(2), reader.GetInt16(3),
                    new ResourceCost(reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6), reader.GetInt64(7)),
                    reader.GetFieldValue<DateTimeOffset>(8));
        }
        return null;
    }

    private static async Task<(short CastleLevel, DateTimeOffset CalculatedAt)> ReadCastleAndProductionTimeAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT pc.castle_level, ps.last_calculated_at
              FROM player_characters pc
              JOIN character_production_state ps ON ps.character_id = pc.id
             WHERE pc.id = @character_id;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var level = reader.GetInt16(0);
        var time = reader.GetFieldValue<DateTimeOffset>(1);
        return (level, time);
    }

    private static async Task<IReadOnlyList<ConstructionState>> ReadConstructionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, CancellationToken cancellationToken)
    {
        var result = new List<ConstructionState>();
        await using var command = new NpgsqlCommand("""
            SELECT id, building_id, target_level, queue_slot, completes_at
              FROM construction_queue WHERE character_id = @character_id
             ORDER BY queue_slot;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new ConstructionState(reader.GetGuid(0), reader.GetString(1),
                reader.GetInt16(2), reader.GetInt16(3), reader.GetFieldValue<DateTimeOffset>(4)));
        return result;
    }
}
