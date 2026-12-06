using Npgsql;
using Realms.Core.Economy;
using Realms.Core.Military;

namespace Realms.Infrastructure.Military;

public sealed record TroopTrainingOption(string Id, string Name, string Class, short Tier,
    short RequiredBarracksLevel, long Quantity, long Wounded);
public sealed record ActiveTraining(Guid Id, string TroopId, long Quantity, DateTimeOffset CompletesAt);
public sealed record TrainingState(Guid CharacterId, IReadOnlyList<TroopTrainingOption> Troops,
    ActiveTraining? Queue);
public sealed record TrainingStarted(Guid QueueId, string TroopId, int Quantity,
    ResourceCost Cost, DateTimeOffset CompletesAt, bool AlreadyProcessed = false);

public sealed class TrainingRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Transactional, server-authoritative troop training and completion.</summary>
public sealed class TroopTrainingService(NpgsqlDataSource dataSource)
{
    public async Task<TrainingState?> GetStateAsync(Guid accountId, Guid characterId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken))
            return null;

        await CompleteDueTrainingAsync(connection, transaction, characterId, DateTimeOffset.UtcNow, cancellationToken);
        var troops = new List<TroopTrainingOption>();
        await using (var command = new NpgsqlCommand("""
            SELECT d.id, d.display_name, d.troop_class, d.tier, d.barracks_level_required,
                   COALESCE(t.quantity, 0), COALESCE(t.wounded, 0)
              FROM troop_definitions d
              LEFT JOIN character_troops t
                ON t.character_id = @character_id AND t.troop_id = d.id
             ORDER BY d.troop_class, d.tier;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                troops.Add(new TroopTrainingOption(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4),
                    reader.GetInt64(5), reader.GetInt64(6)));
        }

        ActiveTraining? queue = null;
        await using (var command = new NpgsqlCommand("""
            SELECT id, troop_id, quantity, completes_at
              FROM troop_training_queue WHERE character_id = @character_id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
                queue = new ActiveTraining(reader.GetGuid(0), reader.GetString(1),
                    reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3));
        }

        await transaction.CommitAsync(cancellationToken);
        return new TrainingState(characterId, troops, queue);
    }

    public async Task<TrainingStarted> StartAsync(Guid accountId, Guid characterId,
        string troopId, int quantity, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = troopId?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedId) || normalizedId.Length > 64)
            throw new TrainingRequestException("invalid_troop", "Wybierz prawidłowy typ jednostki.");
        if (quantity is < 1 or > 100_000)
            throw new TrainingRequestException("invalid_quantity", "Liczba jednostek musi wynosić od 1 do 100 000.");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128)
            throw new TrainingRequestException("invalid_idempotency_key", "Klucz operacji musi mieć od 8 do 128 znaków.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken))
            throw new TrainingRequestException("character_not_found", "Nie znaleziono postaci.");

        var key = $"{characterId:N}:{idempotencyKey}";
        var prior = await FindPriorAsync(connection, transaction, characterId, key, cancellationToken);
        if (prior is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return prior with { AlreadyProcessed = true };
        }

        var now = DateTimeOffset.UtcNow;
        await CompleteDueTrainingAsync(connection, transaction, characterId, now, cancellationToken);
        await using (var queueCheck = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM troop_training_queue WHERE character_id = @character_id);",
            connection, transaction))
        {
            queueCheck.Parameters.AddWithValue("character_id", characterId);
            if ((bool)(await queueCheck.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new TrainingRequestException("training_queue_full", "Koszary mają już aktywną kolejkę szkolenia.");
        }

        short barracksLevel;
        await using (var command = new NpgsqlCommand("""
            SELECT level FROM character_buildings
             WHERE character_id = @character_id AND building_id = 'barracks'
             FOR UPDATE;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            barracksLevel = (short)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
        }

        string name; short requiredLevel; int secondsPerUnit;
        long foodPerUnit, woodPerUnit, stonePerUnit, goldPerUnit;
        await using (var command = new NpgsqlCommand("""
            SELECT display_name, barracks_level_required, training_seconds,
                   food_cost, wood_cost, stone_cost, gold_cost
              FROM troop_definitions WHERE id = @troop_id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("troop_id", normalizedId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new TrainingRequestException("troop_not_found", "Nie znaleziono takiej jednostki.");
            name = reader.GetString(0);
            requiredLevel = reader.GetInt16(1);
            secondsPerUnit = reader.GetInt32(2);
            foodPerUnit = reader.GetInt64(3); woodPerUnit = reader.GetInt64(4);
            stonePerUnit = reader.GetInt64(5); goldPerUnit = reader.GetInt64(6);
        }

        if (barracksLevel < requiredLevel)
            throw new TrainingRequestException("barracks_requirement",
                $"Koszary muszą mieć co najmniej poziom {requiredLevel}.");

        decimal technologyBonus;
        await using (var command = new NpgsqlCommand("""
            SELECT COALESCE(sum(p.level * d.effect_per_level), 0)
              FROM character_research p
              JOIN research_definitions d ON d.id = p.research_id
             WHERE p.character_id = @character_id AND d.effect_key = 'training_speed_pct';
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            technologyBonus = (decimal)(await command.ExecuteScalarAsync(cancellationToken) ?? 0m);
        }

        var quote = TroopTrainingCalculator.Calculate(quantity, barracksLevel, requiredLevel,
            secondsPerUnit, new ResourceCost(foodPerUnit, woodPerUnit, stonePerUnit, goldPerUnit),
            technologyBonus);
        var wallet = await ReadWalletAsync(connection, transaction, characterId, cancellationToken);
        ResourceWallet after;
        try { after = quote.Cost.ApplyTo(wallet); }
        catch (InvalidOperationException exception)
        { throw new TrainingRequestException("insufficient_resources", exception.Message); }

        var completesAt = now.Add(quote.Duration);
        var queueId = Guid.NewGuid();
        await PersistSpendAsync(connection, transaction, characterId, wallet, after, quote.Cost, key, cancellationToken);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO troop_training_queue
                (id, character_id, troop_id, quantity, started_at, completes_at,
                 food_cost, wood_cost, stone_cost, gold_cost, command_idempotency_key)
            VALUES (@id, @character_id, @troop_id, @quantity, @started, @completes,
                    @food, @wood, @stone, @gold, @key);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", queueId);
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("troop_id", normalizedId);
            insert.Parameters.AddWithValue("quantity", quantity);
            insert.Parameters.AddWithValue("started", now);
            insert.Parameters.AddWithValue("completes", completesAt);
            insert.Parameters.AddWithValue("food", quote.Cost.Food);
            insert.Parameters.AddWithValue("wood", quote.Cost.Wood);
            insert.Parameters.AddWithValue("stone", quote.Cost.Stone);
            insert.Parameters.AddWithValue("gold", quote.Cost.Gold);
            insert.Parameters.AddWithValue("key", key);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new TrainingStarted(queueId, normalizedId, quantity, quote.Cost, completesAt);
    }

    private static async Task<bool> LockOwnedCharacterAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid accountId, Guid characterId, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND account_id = @account_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("account_id", accountId);
        return await command.ExecuteScalarAsync(token) is not null;
    }

    private static async Task<ResourceWallet> ReadWalletAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, CancellationToken token)
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var command = new NpgsqlCommand("""
            SELECT resource_type, amount FROM character_resources WHERE character_id = @character_id;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) values[reader.GetString(0)] = reader.GetInt64(1);
        return new ResourceWallet(values.GetValueOrDefault("food"), values.GetValueOrDefault("wood"),
            values.GetValueOrDefault("stone"), values.GetValueOrDefault("gold"),
            values.GetValueOrDefault("crystals"));
    }

    private static async Task PersistSpendAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, ResourceWallet before, ResourceWallet after, ResourceCost cost, string key,
        CancellationToken token)
    {
        var rows = new[] { ("food", after.Food, cost.Food), ("wood", after.Wood, cost.Wood),
            ("stone", after.Stone, cost.Stone), ("gold", after.Gold, cost.Gold) };
        foreach (var row in rows)
        {
            if (row.Item3 == 0) continue;
            await using var update = new NpgsqlCommand("""
                UPDATE character_resources SET amount = @amount, updated_at = now()
                 WHERE character_id = @character_id AND resource_type = @resource;
                """, connection, transaction);
            update.Parameters.AddWithValue("amount", row.Item2);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("resource", row.Item1);
            if (await update.ExecuteNonQueryAsync(token) != 1)
                throw new InvalidOperationException($"Missing resource row: {row.Item1}");
            await using var ledger = new NpgsqlCommand("""
                INSERT INTO resource_transactions
                    (character_id, resource_type, delta, reason, idempotency_key)
                VALUES (@character_id, @resource, @delta, 'troop_training', @key);
                """, connection, transaction);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource", row.Item1);
            ledger.Parameters.AddWithValue("delta", -row.Item3);
            ledger.Parameters.AddWithValue("key", $"training:{key}:{row.Item1}");
            await ledger.ExecuteNonQueryAsync(token);
        }
    }

    private static async Task CompleteDueTrainingAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, DateTimeOffset now, CancellationToken token)
    {
        Guid queueId; string troopId, key; long quantity;
        await using (var command = new NpgsqlCommand("""
            SELECT id, troop_id, quantity, command_idempotency_key
              FROM troop_training_queue
             WHERE character_id = @character_id AND completes_at <= @now
             FOR UPDATE;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("now", now);
            await using var reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token)) return;
            queueId = reader.GetGuid(0); troopId = reader.GetString(1);
            quantity = reader.GetInt64(2); key = reader.GetString(3);
        }

        await using (var inventory = new NpgsqlCommand("""
            INSERT INTO character_troops (character_id, troop_id, quantity, wounded)
            VALUES (@character_id, @troop_id, @quantity, 0)
            ON CONFLICT (character_id, troop_id)
            DO UPDATE SET quantity = character_troops.quantity + EXCLUDED.quantity, updated_at = now();
            """, connection, transaction))
        {
            inventory.Parameters.AddWithValue("character_id", characterId);
            inventory.Parameters.AddWithValue("troop_id", troopId);
            inventory.Parameters.AddWithValue("quantity", quantity);
            await inventory.ExecuteNonQueryAsync(token);
        }

        await using (var history = new NpgsqlCommand("""
            INSERT INTO troop_training_history
                (character_id, troop_id, quantity, completed_at, command_idempotency_key)
            VALUES (@character_id, @troop_id, @quantity, @now, @key);
            """, connection, transaction))
        {
            history.Parameters.AddWithValue("character_id", characterId);
            history.Parameters.AddWithValue("troop_id", troopId);
            history.Parameters.AddWithValue("quantity", quantity);
            history.Parameters.AddWithValue("now", now);
            history.Parameters.AddWithValue("key", key);
            await history.ExecuteNonQueryAsync(token);
        }

        await using var delete = new NpgsqlCommand("DELETE FROM troop_training_queue WHERE id = @id;", connection, transaction);
        delete.Parameters.AddWithValue("id", queueId);
        await delete.ExecuteNonQueryAsync(token);
    }

    private static async Task<TrainingStarted?> FindPriorAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, string key, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT id, troop_id, quantity, food_cost, wood_cost, stone_cost, gold_cost, completes_at
              FROM troop_training_queue WHERE character_id = @character_id AND command_idempotency_key = @key
            UNION ALL
            SELECT NULL::uuid, troop_id, quantity, 0::bigint, 0::bigint, 0::bigint, 0::bigint, completed_at
              FROM troop_training_history WHERE character_id = @character_id AND command_idempotency_key = @key
            LIMIT 1;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("key", key);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        return new TrainingStarted(reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0),
            reader.GetString(1), checked((int)reader.GetInt64(2)),
            new ResourceCost(reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6)),
            reader.GetFieldValue<DateTimeOffset>(7));
    }
}
