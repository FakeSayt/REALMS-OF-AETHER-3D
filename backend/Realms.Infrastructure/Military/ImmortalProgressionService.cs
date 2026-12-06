using Npgsql;

namespace Realms.Infrastructure.Military;

public sealed record ImmortalSkillState(
    string Id, string Name, string Description, string EffectKey,
    decimal EffectPerLevel, short Level, short MaxLevel, short UnlockImmortalLevel);

public sealed record ImmortalRosterEntry(
    Guid Id, string DefinitionId, string Name, string Role, string Rarity, string Element,
    short Level, short Stars, long Experience,
    int Attack, int Defense, int Health,
    IReadOnlyList<ImmortalSkillState> Skills);

/// <summary>Reads the authenticated character's Immortal collection and role skill progress.</summary>
public sealed class ImmortalProgressionService(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<ImmortalRosterEntry>?> GetRosterAsync(
        Guid accountId, Guid characterId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var ownership = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND account_id = @account_id AND deleted_at IS NULL
             FOR SHARE;
            """, connection, transaction))
        {
            ownership.Parameters.AddWithValue("character_id", characterId);
            ownership.Parameters.AddWithValue("account_id", accountId);
            if (await ownership.ExecuteScalarAsync(cancellationToken) is null)
                return null;
        }

        var entries = new Dictionary<Guid, (string DefinitionId, string Name, string Role,
            string Rarity, string Element, short Level, short Stars, long Experience,
            int Attack, int Defense, int Health, List<ImmortalSkillState> Skills)>();

        await using (var command = new NpgsqlCommand("""
            SELECT ci.id, definition.id, definition.display_name, definition.role,
                   definition.rarity, definition.element, ci.level, ci.stars, ci.experience,
                   definition.base_attack, definition.base_defense, definition.base_health,
                   skill.id, skill.display_name, skill.description, skill.effect_key,
                   skill.effect_per_level, owned.level, skill.max_level,
                   skill.unlock_immortal_level
              FROM character_immortals ci
              JOIN immortal_definitions definition
                ON definition.id = ci.immortal_definition_id
              LEFT JOIN character_immortal_skills owned
                ON owned.character_id = ci.character_id AND owned.immortal_id = ci.id
              LEFT JOIN immortal_skill_definitions skill
                ON skill.id = owned.skill_id
             WHERE ci.character_id = @character_id
             ORDER BY ci.acquired_at, definition.display_name, skill.id;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetGuid(0);
                if (!entries.TryGetValue(id, out var entry))
                {
                    entry = (reader.GetString(1), reader.GetString(2), reader.GetString(3),
                        reader.GetString(4), reader.GetString(5), reader.GetInt16(6),
                        reader.GetInt16(7), reader.GetInt64(8), reader.GetInt32(9),
                        reader.GetInt32(10), reader.GetInt32(11), []);
                }

                if (!reader.IsDBNull(12))
                    entry.Skills.Add(new ImmortalSkillState(
                        reader.GetString(12), reader.GetString(13), reader.GetString(14),
                        reader.GetString(15), reader.GetDecimal(16), reader.GetInt16(17),
                        reader.GetInt16(18), reader.GetInt16(19)));

                entries[id] = entry;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return entries.Select(pair => new ImmortalRosterEntry(
            pair.Key, pair.Value.DefinitionId, pair.Value.Name, pair.Value.Role,
            pair.Value.Rarity, pair.Value.Element, pair.Value.Level, pair.Value.Stars,
            pair.Value.Experience, pair.Value.Attack, pair.Value.Defense, pair.Value.Health,
            pair.Value.Skills)).ToArray();
    }
}
