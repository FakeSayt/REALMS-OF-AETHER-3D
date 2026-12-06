using Npgsql;
using Realms.Core.Military;

namespace Realms.Infrastructure.Military;

public sealed class MarchBattleRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Loads both Marches from authoritative PostgreSQL state, simulates the encounter,
/// and stores an immutable report. Both Marches must have arrived at the same world hex.
/// </summary>
public sealed class MarchBattleService(
    NpgsqlDataSource dataSource,
    BattleReportService reports, BattleCasualtyService casualties)
{
    private sealed record MarchHeader(Guid CharacterId, Guid RealmId, Guid? DragonId, int Q, int R);
    private sealed record LoadedMarch(MarchHeader Header, BattleSquad Squad);

    public async Task<Guid> ResolveAsync(
        Guid accountId, Guid attackerCharacterId, Guid attackerMarchId,
        Guid defenderCharacterId, Guid defenderMarchId, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (attackerMarchId == defenderMarchId)
            throw new MarchBattleRequestException("invalid_march", "Attacker and defender Marches must be different.");
        if (attackerCharacterId == defenderCharacterId)
            throw new MarchBattleRequestException("invalid_opponent", "A character cannot attack itself.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var attacker = await LoadMarchAsync(connection, transaction, attackerCharacterId,
            attackerMarchId, accountId, true, cancellationToken);
        if (attacker is null)
            throw new MarchBattleRequestException("attacker_march_not_found", "Attacking March was not found, is not owned by this account, or has not arrived at its destination.");

        var defender = await LoadMarchAsync(connection, transaction, defenderCharacterId,
            defenderMarchId, null, false, cancellationToken);
        if (defender is null)
            throw new MarchBattleRequestException("defender_march_not_found", "Defending March was not found or has not arrived at its destination.");
        if (attacker.Header.RealmId != defender.Header.RealmId)
            throw new MarchBattleRequestException("different_realm", "Both Marches must belong to the same realm.");
        if (attacker.Header.Q != defender.Header.Q || attacker.Header.R != defender.Header.R)
            throw new MarchBattleRequestException("marches_not_co_located", "Both Marches must be at the same world-map hex before combat.");

        var result = BattleSimulator.Simulate(attacker.Squad, defender.Squad);
        await transaction.CommitAsync(cancellationToken);

        try
        {
            var reportId = await reports.SaveAsync("pvp", attackerCharacterId, attackerMarchId,
                defenderCharacterId, defenderMarchId, "march", defenderMarchId.ToString(),
                idempotencyKey, attacker.Squad, defender.Squad, result, cancellationToken);
            await casualties.ApplyAsync(reportId, cancellationToken);
            return reportId;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new MarchBattleRequestException("march_changed", "A March changed while the battle was being recorded. Retry the battle.");
        }
    }

    private static async Task<LoadedMarch?> LoadMarchAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, Guid marchId, Guid? accountId, bool attacker,
        CancellationToken cancellationToken)
    {
        await using var headerCommand = new NpgsqlCommand("""
            SELECT pc.realm_id, cm.dragon_id, j.target_q, j.target_r
              FROM character_marches cm
              JOIN player_characters pc ON pc.id = cm.character_id
              JOIN march_journeys j ON j.march_id = cm.id
                                   AND j.character_id = cm.character_id
                                   AND j.state = 'at_target'
             WHERE cm.id = @march_id
               AND cm.character_id = @character_id
               AND cm.is_unlocked = TRUE
               AND cm.status = 'marching'
               AND pc.deleted_at IS NULL
               AND (@account_id IS NULL OR pc.account_id = @account_id)
             ORDER BY j.created_at DESC
             LIMIT 1
             FOR UPDATE OF cm;
            """, connection, transaction);
        headerCommand.Parameters.AddWithValue("march_id", marchId);
        headerCommand.Parameters.AddWithValue("character_id", characterId);
        headerCommand.Parameters.AddWithValue("account_id", (object?)accountId ?? DBNull.Value);
        await using var headerReader = await headerCommand.ExecuteReaderAsync(cancellationToken);
        if (!await headerReader.ReadAsync(cancellationToken)) return null;
        var header = new MarchHeader(characterId, headerReader.GetGuid(0),
            headerReader.IsDBNull(1) ? null : headerReader.GetGuid(1),
            headerReader.GetInt32(2), headerReader.GetInt32(3));
        await headerReader.DisposeAsync();

        var immortals = new List<BattleUnit>();
        await using (var immortalCommand = new NpgsqlCommand("""
            SELECT mi.slot_position, ci.id, idf.display_name,
                   idf.base_attack, idf.base_defense, idf.base_health, ci.level
              FROM march_immortal_slots mi
              JOIN character_immortals ci
                ON ci.id = mi.immortal_id AND ci.character_id = mi.character_id
              JOIN immortal_definitions idf ON idf.id = ci.immortal_definition_id
             WHERE mi.march_id = @march_id AND mi.character_id = @character_id
             ORDER BY mi.slot_position;
            """, connection, transaction))
        {
            immortalCommand.Parameters.AddWithValue("march_id", marchId);
            immortalCommand.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await immortalCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var level = reader.GetInt16(6);
                var scale = 1d + (level - 1) * 0.05d;
                var slot = reader.GetInt16(0);
                immortals.Add(new BattleUnit(
                    $"immortal:{reader.GetGuid(1)}", reader.GetString(2),
                    Scale(reader.GetInt32(3), scale), Scale(reader.GetInt32(4), scale),
                    Scale(reader.GetInt32(5), scale), 1,
                    slot <= 3 ? BattleRow.Front : BattleRow.Back));
            }
        }

        if (immortals.Count != 5)
            throw new MarchBattleRequestException("incomplete_formation", "Each March must have five assigned Immortals (three front and two back).");

        var troops = new List<BattleUnit>();
        await using (var troopCommand = new NpgsqlCommand("""
            SELECT td.id, td.display_name, td.attack, td.defense, td.health, ta.quantity
              FROM troop_allocations ta
              JOIN troop_definitions td ON td.id = ta.troop_id
              JOIN character_troops ct
                ON ct.character_id = ta.character_id AND ct.troop_id = ta.troop_id
             WHERE ta.character_id = @character_id
               AND ta.assignment_type = 'march'
               AND ta.assignment_id = @march_id
               AND ta.quantity > 0
             ORDER BY td.tier, td.troop_class;
            """, connection, transaction))
        {
            troopCommand.Parameters.AddWithValue("character_id", characterId);
            troopCommand.Parameters.AddWithValue("march_id", marchId);
            await using var reader = await troopCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                troops.Add(new BattleUnit($"troop:{reader.GetString(0)}", reader.GetString(1),
                    reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4),
                    reader.GetInt64(5), BattleRow.Front));
        }

        BattleUnit? dragon = null;
        if (header.DragonId is Guid dragonId)
        {
            await using var dragonCommand = new NpgsqlCommand("""
                SELECT dd.display_name, dd.base_attack, dd.base_defense, dd.base_health, cd.level
                  FROM character_dragons cd
                  JOIN dragon_definitions dd ON dd.id = cd.dragon_definition_id
                 WHERE cd.id = @dragon_id AND cd.character_id = @character_id;
                """, connection, transaction);
            dragonCommand.Parameters.AddWithValue("dragon_id", dragonId);
            dragonCommand.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await dragonCommand.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var scale = 1d + (reader.GetInt16(4) - 1) * 0.05d;
                dragon = new BattleUnit($"dragon:{dragonId}", reader.GetString(0),
                    Scale(reader.GetInt32(1), scale), Scale(reader.GetInt32(2), scale),
                    Scale(reader.GetInt32(3), scale), 1, BattleRow.Back, true);
            }
            else
                throw new MarchBattleRequestException("dragon_not_found", "Assigned Dragon is no longer owned by the character.");
        }

        try
        {
            var squad = new BattleSquad(immortals, troops, dragon);
            squad.Validate();
            return new LoadedMarch(header, squad);
        }
        catch (ArgumentException exception)
        {
            throw new MarchBattleRequestException("invalid_formation", exception.Message);
        }
    }

    private static int Scale(int value, double multiplier) =>
        checked((int)Math.Round(value * multiplier, MidpointRounding.AwayFromZero));
}
