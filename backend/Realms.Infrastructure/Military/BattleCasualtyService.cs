using System.Text.Json;
using Npgsql;
using Realms.Core.Military;

namespace Realms.Infrastructure.Military;

/// <summary>
/// Applies persisted server-calculated troop losses exactly once per report side.
/// Wounded troops leave the healthy inventory and enter the Hospital wounded count;
/// dead troops are permanently removed. March allocation is reduced by all losses.
/// </summary>
public sealed class BattleCasualtyService(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task ApplyAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid attackerCharacterId;
        Guid? defenderCharacterId;
        Guid? attackerMarchId;
        Guid? defenderMarchId;
        string attackerResultsJson;
        string defenderResultsJson;

        await using (var report = new NpgsqlCommand("""
            SELECT attacker_character_id, defender_character_id,
                   attacker_march_id, defender_march_id,
                   attacker_unit_results::text, defender_unit_results::text
              FROM battle_reports
             WHERE id = @report_id AND status = 'completed'
             FOR UPDATE;
            """, connection, transaction))
        {
            report.Parameters.AddWithValue("report_id", reportId);
            await using var reader = await report.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Completed battle report was not found.");
            attackerCharacterId = reader.GetGuid(0);
            defenderCharacterId = reader.IsDBNull(1) ? null : reader.GetGuid(1);
            attackerMarchId = reader.IsDBNull(2) ? null : reader.GetGuid(2);
            defenderMarchId = reader.IsDBNull(3) ? null : reader.GetGuid(3);
            attackerResultsJson = reader.GetString(4);
            defenderResultsJson = reader.GetString(5);
        }

        await ApplySideAsync(connection, transaction, reportId, attackerCharacterId,
            attackerMarchId, "attacker", attackerResultsJson, cancellationToken);

        if (defenderCharacterId is Guid defenderId)
            await ApplySideAsync(connection, transaction, reportId, defenderId,
                defenderMarchId, "defender", defenderResultsJson, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task ApplySideAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid reportId,
        Guid characterId, Guid? marchId, string side, string resultsJson,
        CancellationToken cancellationToken)
    {
        var results = JsonSerializer.Deserialize<List<BattleUnitResult>>(resultsJson, JsonOptions)
            ?? throw new InvalidOperationException("Battle unit results are invalid.");
        var troopResults = results.Where(x => x.UnitId.StartsWith("troop:", StringComparison.Ordinal)).ToList();
        var casualties = BattleCasualtyCalculator.Calculate(troopResults);

        await using (var marker = new NpgsqlCommand("""
            INSERT INTO battle_casualty_applications (report_id, character_id, side)
            VALUES (@report_id, @character_id, @side)
            ON CONFLICT DO NOTHING;
            """, connection, transaction))
        {
            marker.Parameters.AddWithValue("report_id", reportId);
            marker.Parameters.AddWithValue("character_id", characterId);
            marker.Parameters.AddWithValue("side", side);
            if (await marker.ExecuteNonQueryAsync(cancellationToken) == 0)
                return;
        }

        foreach (var casualty in casualties.Where(x => x.TotalLosses > 0))
        {
            await using (var inventory = new NpgsqlCommand("""
                UPDATE character_troops
                   SET quantity = quantity - @losses,
                       wounded = wounded + @wounded,
                       updated_at = now()
                 WHERE character_id = @character_id
                   AND troop_id = @troop_id
                   AND quantity >= @losses;
                """, connection, transaction))
            {
                inventory.Parameters.AddWithValue("losses", casualty.TotalLosses);
                inventory.Parameters.AddWithValue("wounded", casualty.Wounded);
                inventory.Parameters.AddWithValue("character_id", characterId);
                inventory.Parameters.AddWithValue("troop_id", casualty.TroopId);
                if (await inventory.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new InvalidOperationException(
                        $"Troop inventory changed before casualty application ({casualty.TroopId}).");
            }

            if (marchId is Guid assignedMarchId)
            {
                await using var allocation = new NpgsqlCommand("""
                    UPDATE troop_allocations
                       SET quantity = quantity - @losses
                     WHERE character_id = @character_id
                       AND troop_id = @troop_id
                       AND assignment_type = 'march'
                       AND assignment_id = @march_id
                       AND quantity > @losses;
                    """, connection, transaction);
                allocation.Parameters.AddWithValue("losses", casualty.TotalLosses);
                allocation.Parameters.AddWithValue("character_id", characterId);
                allocation.Parameters.AddWithValue("troop_id", casualty.TroopId);
                allocation.Parameters.AddWithValue("march_id", assignedMarchId);
                var updated = await allocation.ExecuteNonQueryAsync(cancellationToken);
                if (updated == 0)
                {
                    await using var remove = new NpgsqlCommand("""
                        DELETE FROM troop_allocations
                         WHERE character_id = @character_id
                           AND troop_id = @troop_id
                           AND assignment_type = 'march'
                           AND assignment_id = @march_id
                           AND quantity = @losses;
                        """, connection, transaction);
                    remove.Parameters.AddWithValue("character_id", characterId);
                    remove.Parameters.AddWithValue("troop_id", casualty.TroopId);
                    remove.Parameters.AddWithValue("march_id", assignedMarchId);
                    remove.Parameters.AddWithValue("losses", casualty.TotalLosses);
                    if (await remove.ExecuteNonQueryAsync(cancellationToken) != 1)
                        throw new InvalidOperationException(
                            $"March allocation changed before casualty application ({casualty.TroopId}).");
                }
            }
        }
    }
}
