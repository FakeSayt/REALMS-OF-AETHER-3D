using Npgsql;
using Realms.Core.Economy;
using Realms.Core.Research;

namespace Realms.Infrastructure.Research;

public sealed record ResearchProgress(string Id, string Name, string Branch, short Level, short MaxLevel,
    string EffectKey, decimal EffectPerLevel, short AcademyLevelRequired);
public sealed record ActiveResearch(Guid Id, string ResearchId, short TargetLevel, DateTimeOffset CompletesAt);
public sealed record ResearchState(Guid CharacterId, IReadOnlyList<ResearchProgress> Technologies,
    ActiveResearch? Queue);
public sealed record ResearchStarted(Guid QueueId, string ResearchId, short TargetLevel,
    ResourceCost Cost, DateTimeOffset CompletesAt, bool AlreadyProcessed = false);

public sealed class ResearchRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Server-authoritative Academy research. All costs, prerequisites and completions are verified in PostgreSQL transactions.</summary>
public sealed class AcademyResearchService(NpgsqlDataSource dataSource)
{
    public async Task<ResearchState?> GetStateAsync(Guid accountId, Guid characterId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken))
            return null;

        await CompleteDueResearchAsync(connection, transaction, characterId, DateTimeOffset.UtcNow, cancellationToken);
        var technologies = new List<ResearchProgress>();
        await using (var command = new NpgsqlCommand("""
            SELECT d.id, d.display_name, d.branch, p.level, d.max_level,
                   d.effect_key, d.effect_per_level, d.academy_level_required
              FROM research_definitions d
              JOIN character_research p ON p.research_id = d.id
             WHERE p.character_id = @character_id
             ORDER BY d.branch, d.id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                technologies.Add(new ResearchProgress(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4),
                    reader.GetString(5), reader.GetDecimal(6), reader.GetInt16(7)));
        }

        ActiveResearch? queue = null;
        await using (var command = new NpgsqlCommand("""
            SELECT id, research_id, target_level, completes_at
              FROM research_queue WHERE character_id = @character_id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
                queue = new ActiveResearch(reader.GetGuid(0), reader.GetString(1),
                    reader.GetInt16(2), reader.GetFieldValue<DateTimeOffset>(3));
        }

        await transaction.CommitAsync(cancellationToken);
        return new ResearchState(characterId, technologies, queue);
    }

    public async Task<ResearchStarted> StartAsync(Guid accountId, Guid characterId, string researchId,
        string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var normalizedId = researchId?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedId) || normalizedId.Length > 64)
            throw new ResearchRequestException("invalid_research", "Wybierz prawidłową technologię.");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128)
            throw new ResearchRequestException("invalid_idempotency_key", "Klucz operacji musi mieć od 8 do 128 znaków.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnedCharacterAsync(connection, transaction, accountId, characterId, cancellationToken))
            throw new ResearchRequestException("character_not_found", "Nie znaleziono postaci.");

        var key = $"{characterId:N}:{idempotencyKey}";
        var prior = await FindPriorAsync(connection, transaction, characterId, key, cancellationToken);
        if (prior is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return prior with { AlreadyProcessed = true };
        }

        var now = DateTimeOffset.UtcNow;
        await CompleteDueResearchAsync(connection, transaction, characterId, now, cancellationToken);

        string name;
        short academyRequired, maxLevel, currentLevel, prerequisiteLevel;
        string? prerequisiteId;
        long food, wood, stone, gold;
        int durationSeconds;
        await using (var command = new NpgsqlCommand("""
            SELECT d.display_name, d.academy_level_required, d.max_level, p.level,
                   d.prerequisite_research_id, d.prerequisite_level,
                   d.food_base_cost, d.wood_base_cost, d.stone_base_cost, d.gold_base_cost,
                   d.base_duration_seconds
              FROM research_definitions d
              JOIN character_research p ON p.research_id = d.id AND p.character_id = @character_id
             WHERE d.id = @research_id
             FOR UPDATE OF p;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("research_id", normalizedId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new ResearchRequestException("research_not_found", "Nie znaleziono takiej technologii.");
            name = reader.GetString(0);
            academyRequired = reader.GetInt16(1);
            maxLevel = reader.GetInt16(2);
            currentLevel = reader.GetInt16(3);
            prerequisiteId = reader.IsDBNull(4) ? null : reader.GetString(4);
            prerequisiteLevel = reader.GetInt16(5);
            food = reader.GetInt64(6); wood = reader.GetInt64(7);
            stone = reader.GetInt64(8); gold = reader.GetInt64(9);
            durationSeconds = reader.GetInt32(10);
        }

        await using (var queueCheck = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM research_queue WHERE character_id = @character_id);",
            connection, transaction))
        {
            queueCheck.Parameters.AddWithValue("character_id", characterId);
            if ((bool)(await queueCheck.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new ResearchRequestException("research_queue_full", "Akademia ma już aktywne badanie.");
        }

        var academyLevel = await ReadAcademyLevelAsync(connection, transaction, characterId, cancellationToken);
        if (academyLevel < academyRequired)
            throw new ResearchRequestException("academy_requirement", $"Akademia musi mieć poziom {academyRequired}.");
        if (currentLevel >= maxLevel)
            throw new ResearchRequestException("research_max_level", "Ta technologia osiągnęła maksymalny poziom.");
        if (prerequisiteId is not null)
        {
            await using var prerequisite = new NpgsqlCommand("""
                SELECT level FROM character_research
                 WHERE character_id = @character_id AND research_id = @research_id;
                """, connection, transaction);
            prerequisite.Parameters.AddWithValue("character_id", characterId);
            prerequisite.Parameters.AddWithValue("research_id", prerequisiteId);
            var result = await prerequisite.ExecuteScalarAsync(cancellationToken);
            if (result is not short level || level < prerequisiteLevel)
                throw new ResearchRequestException("research_prerequisite",
                    $"Najpierw rozwiń technologię {prerequisiteId} do poziomu {prerequisiteLevel}.");
        }

        var quote = ResearchCalculator.Calculate(currentLevel, maxLevel,
            new ResourceCost(food, wood, stone, gold), TimeSpan.FromSeconds(durationSeconds));
        var balances = await ReadBalancesAsync(connection, transaction, characterId, cancellationToken);
        ResourceWallet after;
        try { after = quote.Cost.ApplyTo(balances); }
        catch (InvalidOperationException exception)
        { throw new ResearchRequestException("insufficient_resources", exception.Message); }

        var queueId = Guid.NewGuid();
        var completesAt = now.Add(quote.Duration);
        await PersistSpendAsync(connection, transaction, characterId, balances, after, quote.Cost, key, cancellationToken);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO research_queue
                (id, character_id, research_id, target_level, started_at, completes_at,
                 food_cost, wood_cost, stone_cost, gold_cost, command_idempotency_key)
            VALUES (@id, @character_id, @research_id, @target, @started, @completes,
                    @food, @wood, @stone, @gold, @key);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", queueId);
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("research_id", normalizedId);
            insert.Parameters.AddWithValue("target", quote.TargetLevel);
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
        return new ResearchStarted(queueId, normalizedId, (short)quote.TargetLevel,
            quote.Cost, completesAt);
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

    private static async Task<short> ReadAcademyLevelAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT level FROM character_buildings
             WHERE character_id = @character_id AND building_id = 'academy';
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        return (short)(await command.ExecuteScalarAsync(token) ?? 0);
    }

    private static async Task<ResourceWallet> ReadBalancesAsync(NpgsqlConnection connection,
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
        var rows = new[] { ("food", before.Food, after.Food, cost.Food), ("wood", before.Wood, after.Wood, cost.Wood),
            ("stone", before.Stone, after.Stone, cost.Stone), ("gold", before.Gold, after.Gold, cost.Gold) };
        foreach (var row in rows)
        {
            if (row.Item4 == 0) continue;
            await using var update = new NpgsqlCommand("""
                UPDATE character_resources SET amount = @amount, updated_at = now()
                 WHERE character_id = @character_id AND resource_type = @resource;
                """, connection, transaction);
            update.Parameters.AddWithValue("amount", row.Item3);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("resource", row.Item1);
            if (await update.ExecuteNonQueryAsync(token) != 1)
                throw new InvalidOperationException($"Missing resource row: {row.Item1}");
            await using var ledger = new NpgsqlCommand("""
                INSERT INTO resource_transactions
                    (character_id, resource_type, delta, reason, idempotency_key)
                VALUES (@character_id, @resource, @delta, 'academy_research', @key);
                """, connection, transaction);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource", row.Item1);
            ledger.Parameters.AddWithValue("delta", -row.Item4);
            ledger.Parameters.AddWithValue("key", $"research:{key}:{row.Item1}");
            await ledger.ExecuteNonQueryAsync(token);
        }
    }

    private static async Task CompleteDueResearchAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, DateTimeOffset now, CancellationToken token)
    {
        Guid queueId; string researchId; short target, current; string key;
        await using (var command = new NpgsqlCommand("""
            SELECT q.id, q.research_id, q.target_level, p.level, q.command_idempotency_key
              FROM research_queue q
              JOIN character_research p ON p.character_id = q.character_id AND p.research_id = q.research_id
             WHERE q.character_id = @character_id AND q.completes_at <= @now
             FOR UPDATE OF q, p;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            command.Parameters.AddWithValue("now", now);
            await using var reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token)) return;
            queueId = reader.GetGuid(0); researchId = reader.GetString(1);
            target = reader.GetInt16(2); current = reader.GetInt16(3); key = reader.GetString(4);
        }

        if (target != current + 1)
            throw new InvalidOperationException("Research queue target does not match current research progress.");
        await using (var update = new NpgsqlCommand("""
            UPDATE character_research SET level = @level, updated_at = @now
             WHERE character_id = @character_id AND research_id = @research_id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("level", target);
            update.Parameters.AddWithValue("now", now);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("research_id", researchId);
            await update.ExecuteNonQueryAsync(token);
        }
        await using (var history = new NpgsqlCommand("""
            INSERT INTO research_history
                (character_id, research_id, from_level, to_level, completed_at, command_idempotency_key)
            VALUES (@character_id, @research_id, @from, @to, @now, @key);
            """, connection, transaction))
        {
            history.Parameters.AddWithValue("character_id", characterId);
            history.Parameters.AddWithValue("research_id", researchId);
            history.Parameters.AddWithValue("from", current);
            history.Parameters.AddWithValue("to", target);
            history.Parameters.AddWithValue("now", now);
            history.Parameters.AddWithValue("key", key);
            await history.ExecuteNonQueryAsync(token);
        }
        await using var delete = new NpgsqlCommand("DELETE FROM research_queue WHERE id = @id;", connection, transaction);
        delete.Parameters.AddWithValue("id", queueId);
        await delete.ExecuteNonQueryAsync(token);
    }

    private static async Task<ResearchStarted?> FindPriorAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid characterId, string key, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT id, research_id, target_level, food_cost, wood_cost, stone_cost, gold_cost, completes_at
              FROM research_queue WHERE character_id = @character_id AND command_idempotency_key = @key
            UNION ALL
            SELECT NULL::uuid, research_id, to_level, 0::bigint, 0::bigint, 0::bigint, 0::bigint, completed_at
              FROM research_history WHERE character_id = @character_id AND command_idempotency_key = @key
            LIMIT 1;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("key", key);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        return new ResearchStarted(reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0),
            reader.GetString(1), reader.GetInt16(2),
            new ResourceCost(reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6)),
            reader.GetFieldValue<DateTimeOffset>(7));
    }
}
