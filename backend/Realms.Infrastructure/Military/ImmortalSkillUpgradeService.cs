using Npgsql;

namespace Realms.Infrastructure.Military;

public sealed record ImmortalSkillUpgrade(
    Guid ImmortalId, string SkillId, short PreviousLevel, short NewLevel,
    long GoldCost, bool AlreadyProcessed = false);

public sealed class ImmortalProgressionRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Server-authoritative, transactional and idempotent Immortal skill upgrades.</summary>
public sealed class ImmortalSkillUpgradeService(NpgsqlDataSource dataSource)
{
    public async Task<ImmortalSkillUpgrade> UpgradeSkillAsync(
        Guid accountId, Guid characterId, Guid immortalId, string skillId,
        string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var normalizedSkill = skillId?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedSkill) || normalizedSkill.Length > 80)
            throw new ImmortalProgressionRequestException("invalid_skill", "Wybierz prawidłową umiejętność.");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128)
            throw new ImmortalProgressionRequestException("invalid_idempotency_key", "Klucz operacji musi mieć od 8 do 128 znaków.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var owner = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND account_id = @account_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            owner.Parameters.AddWithValue("character_id", characterId);
            owner.Parameters.AddWithValue("account_id", accountId);
            if (await owner.ExecuteScalarAsync(cancellationToken) is null)
                throw new ImmortalProgressionRequestException("character_not_found", "Nie znaleziono postaci.");
        }

        var key = $"immortal-skill:{characterId:N}:{idempotencyKey}";
        await using (var prior = new NpgsqlCommand("""
            SELECT immortal_id, skill_id, from_level, to_level, gold_cost
              FROM immortal_skill_upgrade_history
             WHERE command_idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", key);
            await using var reader = await prior.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var result = new ImmortalSkillUpgrade(reader.GetGuid(0), reader.GetString(1),
                    reader.GetInt16(2), reader.GetInt16(3), reader.GetInt64(4), true);
                await reader.DisposeAsync();
                await transaction.CommitAsync(cancellationToken);
                if (result.ImmortalId != immortalId || result.SkillId != normalizedSkill)
                    throw new ImmortalProgressionRequestException("idempotency_key_reused",
                        "Ten klucz został już użyty do innego ulepszenia.");
                return result;
            }
        }

        short immortalLevel, currentLevel, maxLevel, unlockLevel;
        await using (var read = new NpgsqlCommand("""
            SELECT ci.level, owned.level, skill.max_level, skill.unlock_immortal_level
              FROM character_immortals ci
              JOIN immortal_definitions definition
                ON definition.id = ci.immortal_definition_id
              JOIN character_immortal_skills owned
                ON owned.character_id = ci.character_id AND owned.immortal_id = ci.id
              JOIN immortal_skill_definitions skill
                ON skill.id = owned.skill_id AND skill.role = definition.role
             WHERE ci.character_id = @character_id
               AND ci.id = @immortal_id AND skill.id = @skill_id
             FOR UPDATE OF ci, owned;
            """, connection, transaction))
        {
            read.Parameters.AddWithValue("character_id", characterId);
            read.Parameters.AddWithValue("immortal_id", immortalId);
            read.Parameters.AddWithValue("skill_id", normalizedSkill);
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new ImmortalProgressionRequestException("skill_not_owned",
                    "Postać nie posiada tego Immortala lub umiejętność nie pasuje do jego roli.");
            immortalLevel = reader.GetInt16(0);
            currentLevel = reader.GetInt16(1);
            maxLevel = reader.GetInt16(2);
            unlockLevel = reader.GetInt16(3);
        }

        if (immortalLevel < unlockLevel)
            throw new ImmortalProgressionRequestException("immortal_level_requirement",
                $"Immortal musi osiągnąć poziom {unlockLevel}.");
        if (currentLevel >= maxLevel)
            throw new ImmortalProgressionRequestException("skill_max_level", "Umiejętność osiągnęła maksymalny poziom.");

        short nextLevel = checked((short)(currentLevel + 1));
        var goldCost = checked(250L * nextLevel * nextLevel);
        await using (var spend = new NpgsqlCommand("""
            UPDATE character_resources
               SET amount = amount - @cost, updated_at = now()
             WHERE character_id = @character_id AND resource_type = 'gold' AND amount >= @cost
            RETURNING amount;
            """, connection, transaction))
        {
            spend.Parameters.AddWithValue("cost", goldCost);
            spend.Parameters.AddWithValue("character_id", characterId);
            if (await spend.ExecuteScalarAsync(cancellationToken) is null)
                throw new ImmortalProgressionRequestException("insufficient_gold",
                    $"Potrzebujesz {goldCost} złota.");
        }

        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO resource_transactions
                (character_id, resource_type, delta, reason, reference_id, idempotency_key)
            VALUES (@character_id, 'gold', @delta, 'immortal_skill_upgrade', @immortal_id, @key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("delta", -goldCost);
            ledger.Parameters.AddWithValue("immortal_id", immortalId);
            ledger.Parameters.AddWithValue("key", key + ":gold");
            await ledger.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand("""
            UPDATE character_immortal_skills
               SET level = @level, updated_at = now()
             WHERE character_id = @character_id AND immortal_id = @immortal_id AND skill_id = @skill_id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("level", nextLevel);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("immortal_id", immortalId);
            update.Parameters.AddWithValue("skill_id", normalizedSkill);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Immortal skill row disappeared during upgrade.");
        }

        await using (var history = new NpgsqlCommand("""
            INSERT INTO immortal_skill_upgrade_history
                (character_id, immortal_id, skill_id, from_level, to_level, gold_cost, command_idempotency_key)
            VALUES (@character_id, @immortal_id, @skill_id, @from, @to, @cost, @key);
            """, connection, transaction))
        {
            history.Parameters.AddWithValue("character_id", characterId);
            history.Parameters.AddWithValue("immortal_id", immortalId);
            history.Parameters.AddWithValue("skill_id", normalizedSkill);
            history.Parameters.AddWithValue("from", currentLevel);
            history.Parameters.AddWithValue("to", nextLevel);
            history.Parameters.AddWithValue("cost", goldCost);
            history.Parameters.AddWithValue("key", key);
            await history.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ImmortalSkillUpgrade(immortalId, normalizedSkill, currentLevel, nextLevel, goldCost);
    }
}
