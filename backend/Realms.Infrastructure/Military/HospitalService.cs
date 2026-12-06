using Npgsql;

namespace Realms.Infrastructure.Military;

public sealed record HospitalTroopState(string TroopId, string Name, long Healthy, long Wounded);
public sealed record ActiveHealing(Guid Id, string TroopId, long Quantity, DateTimeOffset CompletesAt);
public sealed record HospitalState(Guid CharacterId, short HospitalLevel, long Capacity,
    IReadOnlyList<HospitalTroopState> Troops, ActiveHealing? Queue);
public sealed record HealingStarted(Guid QueueId, string TroopId, long Quantity,
    long FoodCost, long GoldCost, DateTimeOffset CompletesAt, bool AlreadyProcessed = false);

public sealed class HospitalRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Server-authoritative hospital healing with transactional costs and completion.</summary>
public sealed class HospitalService(NpgsqlDataSource dataSource)
{
    public async Task<HospitalState?> GetStateAsync(Guid accountId, Guid characterId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken))
            return null;

        var now = DateTimeOffset.UtcNow;
        await CompleteDueHealingAsync(connection, transaction, characterId, now, cancellationToken);
        short level;
        long capacityPerLevel;
        await using (var command = new NpgsqlCommand("""
            SELECT b.level, r.capacity_per_hospital_level
              FROM character_buildings b CROSS JOIN hospital_rules r
             WHERE b.character_id = @character_id AND b.building_id = 'hospital' AND r.id = 1;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Hospital configuration is missing.");
            level = reader.GetInt16(0);
            capacityPerLevel = reader.GetInt64(1);
        }

        var troops = new List<HospitalTroopState>();
        await using (var command = new NpgsqlCommand("""
            SELECT d.id, d.display_name, t.quantity, t.wounded
              FROM character_troops t
              JOIN troop_definitions d ON d.id = t.troop_id
             WHERE t.character_id = @character_id
             ORDER BY d.troop_class, d.tier;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                troops.Add(new HospitalTroopState(reader.GetString(0), reader.GetString(1),
                    reader.GetInt64(2), reader.GetInt64(3)));
        }

        ActiveHealing? queue = null;
        await using (var command = new NpgsqlCommand("""
            SELECT id, troop_id, quantity, completes_at
              FROM hospital_healing_queue WHERE character_id = @character_id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
                queue = new ActiveHealing(reader.GetGuid(0), reader.GetString(1),
                    reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3));
        }

        await transaction.CommitAsync(cancellationToken);
        return new HospitalState(characterId, level, checked(level * capacityPerLevel), troops, queue);
    }

    public async Task<HealingStarted> StartAsync(Guid accountId, Guid characterId,
        string troopId, long quantity, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = troopId?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedId) || normalizedId.Length > 64)
            throw new HospitalRequestException("invalid_troop", "Wybierz prawidłowy typ jednostki.");
        if (quantity is < 1 or > 100_000_000)
            throw new HospitalRequestException("invalid_quantity", "Liczba rannych musi wynosić od 1 do 100 000 000.");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128)
            throw new HospitalRequestException("invalid_idempotency_key", "Klucz operacji musi mieć od 8 do 128 znaków.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken))
            throw new HospitalRequestException("character_not_found", "Nie znaleziono postaci.");

        var key = $"{characterId:N}:{idempotencyKey}";
        var prior = await FindPriorAsync(connection, transaction, characterId, key, cancellationToken);
        if (prior is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return prior with { AlreadyProcessed = true };
        }

        var now = DateTimeOffset.UtcNow;
        await CompleteDueHealingAsync(connection, transaction, characterId, now, cancellationToken);
        await using (var active = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM hospital_healing_queue WHERE character_id = @character_id);",
            connection, transaction))
        {
            active.Parameters.AddWithValue("character_id", characterId);
            if ((bool)(await active.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new HospitalRequestException("healing_queue_full", "Szpital ma już aktywną kolejkę leczenia.");
        }

        short hospitalLevel;
        await using (var command = new NpgsqlCommand("""
            SELECT level FROM character_buildings
             WHERE character_id = @character_id AND building_id = 'hospital' FOR UPDATE;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            hospitalLevel = (short)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
        }
        if (hospitalLevel < 1)
            throw new HospitalRequestException("hospital_unavailable", "Najpierw zbuduj szpital.");

        long capacityPerLevel, foodPerTroop, goldPerTroop;
        int secondsPerTroop;
        await using (var command = new NpgsqlCommand("""
            SELECT capacity_per_hospital_level, food_cost_per_troop,
                   gold_cost_per_troop, seconds_per_troop
              FROM hospital_rules WHERE id = 1;
            """, connection, transaction))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Hospital rules are missing.");
            capacityPerLevel = reader.GetInt64(0); foodPerTroop = reader.GetInt64(1);
            goldPerTroop = reader.GetInt64(2); secondsPerTroop = reader.GetInt32(3);
        }

        long wounded;
        await using (var command = new NpgsqlCommand("""
            SELECT wounded FROM character_troops
             WHERE character_id = @character_id AND troop_id = @troop_id FOR UPDATE;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("troop_id", normalizedId);
            var value = await command.ExecuteScalarAsync(cancellationToken);
            if (value is null)
                throw new HospitalRequestException("troop_not_found", "Nie znaleziono tego typu jednostek.");
            wounded = (long)value;
        }
        if (quantity > wounded)
            throw new HospitalRequestException("insufficient_wounded", $"Dostępni ranni: {wounded}.");
        var capacity = checked(hospitalLevel * capacityPerLevel);
        if (quantity > capacity)
            throw new HospitalRequestException("hospital_capacity", $"Pojemność szpitala dla jednej kolejki wynosi {capacity}.");

        var foodCost = checked(quantity * foodPerTroop);
        var goldCost = checked(quantity * goldPerTroop);
        var durationSeconds = checked(quantity * secondsPerTroop);
        var completesAt = now.AddSeconds(durationSeconds);
        await SpendResourcesAsync(connection, transaction, characterId, foodCost, goldCost, key, cancellationToken);

        var queueId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO hospital_healing_queue
                (id, character_id, troop_id, quantity, started_at, completes_at,
                 food_cost, gold_cost, command_idempotency_key)
            VALUES (@id, @character_id, @troop_id, @quantity, @started, @completes,
                    @food, @gold, @key);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", queueId);
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("troop_id", normalizedId);
            insert.Parameters.AddWithValue("quantity", quantity);
            insert.Parameters.AddWithValue("started", now);
            insert.Parameters.AddWithValue("completes", completesAt);
            insert.Parameters.AddWithValue("food", foodCost);
            insert.Parameters.AddWithValue("gold", goldCost);
            insert.Parameters.AddWithValue("key", key);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new HealingStarted(queueId, normalizedId, quantity, foodCost, goldCost, completesAt);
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

    private static async Task SpendResourcesAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, long foodCost, long goldCost,
        string key, CancellationToken token)
    {
        foreach (var (resource, cost) in new[] { ("food", foodCost), ("gold", goldCost) })
        {
            if (cost == 0) continue;
            await using var update = new NpgsqlCommand("""
                UPDATE character_resources SET amount = amount - @cost, updated_at = now()
                 WHERE character_id = @character_id AND resource_type = @resource AND amount >= @cost;
                """, connection, transaction);
            update.Parameters.AddWithValue("cost", cost);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("resource", resource);
            if (await update.ExecuteNonQueryAsync(token) != 1)
                throw new HospitalRequestException("insufficient_resources", $"Za mało zasobu: {resource}.");
            await using var ledger = new NpgsqlCommand("""
                INSERT INTO resource_transactions
                    (character_id, resource_type, delta, reason, idempotency_key)
                VALUES (@character_id, @resource, @delta, 'hospital_healing', @key);
                """, connection, transaction);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource", resource);
            ledger.Parameters.AddWithValue("delta", -cost);
            ledger.Parameters.AddWithValue("key", $"healing:{key}:{resource}");
            await ledger.ExecuteNonQueryAsync(token);
        }
    }

    private static async Task CompleteDueHealingAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, DateTimeOffset now, CancellationToken token)
    {
        Guid queueId; string troopId, key; long quantity;
        await using (var command = new NpgsqlCommand("""
            SELECT id, troop_id, quantity, command_idempotency_key
              FROM hospital_healing_queue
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

        await using (var update = new NpgsqlCommand("""
            UPDATE character_troops
               SET wounded = wounded - @quantity,
                   quantity = quantity + @quantity,
                   updated_at = now()
             WHERE character_id = @character_id AND troop_id = @troop_id
               AND wounded >= @quantity;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("quantity", quantity);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("troop_id", troopId);
            if (await update.ExecuteNonQueryAsync(token) != 1)
                throw new InvalidOperationException("Wounded troop inventory changed unexpectedly.");
        }

        await using (var history = new NpgsqlCommand("""
            INSERT INTO hospital_healing_history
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
        await using var delete = new NpgsqlCommand("DELETE FROM hospital_healing_queue WHERE id = @id;", connection, transaction);
        delete.Parameters.AddWithValue("id", queueId);
        await delete.ExecuteNonQueryAsync(token);
    }

    private static async Task<HealingStarted?> FindPriorAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, string key, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT id, troop_id, quantity, food_cost, gold_cost, completes_at
              FROM hospital_healing_queue WHERE character_id = @character_id AND command_idempotency_key = @key
            UNION ALL
            SELECT NULL::uuid, troop_id, quantity, 0::bigint, 0::bigint, completed_at
              FROM hospital_healing_history WHERE character_id = @character_id AND command_idempotency_key = @key
            LIMIT 1;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("key", key);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        return new HealingStarted(reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0),
            reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3),
            reader.GetInt64(4), reader.GetFieldValue<DateTimeOffset>(5));
    }
}
