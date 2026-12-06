using System.Text.Json;
using Npgsql;

namespace Realms.Infrastructure.Military;

public sealed record ImmortalExperienceAward(
    Guid BattleReportId, Guid CharacterId, Guid ImmortalId, long Amount);

/// <summary>
/// Grants server-defined battle participation XP to the Immortals captured in an
/// immutable battle snapshot. The report/character/Immortal unique key makes retries safe.
/// </summary>
public sealed class ImmortalExperienceService(NpgsqlDataSource dataSource)
{
    // Provisional balance values; tune with progression telemetry before launch.
    private const long ParticipationExperience = 50;
    private const long VictoryBonusExperience = 25;

    public async Task<IReadOnlyList<ImmortalExperienceAward>> AwardBattleExperienceAsync(
        Guid battleReportId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid attackerCharacterId;
        Guid? defenderCharacterId;
        string winnerSide;
        string attackerSnapshot;
        string defenderSnapshot;

        await using (var report = new NpgsqlCommand("""
            SELECT attacker_character_id, defender_character_id, winner_side,
                   attacker_snapshot::text, defender_snapshot::text
              FROM battle_reports
             WHERE id = @report_id
             FOR SHARE;
            """, connection, transaction))
        {
            report.Parameters.AddWithValue("report_id", battleReportId);
            await using var reader = await report.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Battle report was not found for Immortal XP award.");
            attackerCharacterId = reader.GetGuid(0);
            defenderCharacterId = reader.IsDBNull(1) ? null : reader.GetGuid(1);
            winnerSide = reader.GetString(2);
            attackerSnapshot = reader.GetString(3);
            defenderSnapshot = reader.GetString(4);
        }

        var participants = new List<(Guid CharacterId, Guid ImmortalId, long Amount)>();
        AddParticipants(attackerSnapshot, attackerCharacterId, winnerSide == "attacker", participants);
        if (defenderCharacterId is Guid defenderId)
            AddParticipants(defenderSnapshot, defenderId, winnerSide == "defender", participants);

        var awarded = new List<ImmortalExperienceAward>();
        foreach (var participant in participants)
        {
            await using var ledger = new NpgsqlCommand("""
                INSERT INTO immortal_experience_ledger
                    (battle_report_id, character_id, immortal_id, amount)
                VALUES (@report_id, @character_id, @immortal_id, @amount)
                ON CONFLICT (battle_report_id, character_id, immortal_id) DO NOTHING
                RETURNING id;
                """, connection, transaction);
            ledger.Parameters.AddWithValue("report_id", battleReportId);
            ledger.Parameters.AddWithValue("character_id", participant.CharacterId);
            ledger.Parameters.AddWithValue("immortal_id", participant.ImmortalId);
            ledger.Parameters.AddWithValue("amount", participant.Amount);
            if (await ledger.ExecuteScalarAsync(cancellationToken) is null)
                continue;

            short currentLevel;
            long currentExperience;
            await using (var state = new NpgsqlCommand("""
                SELECT level, experience FROM character_immortals
                 WHERE character_id = @character_id AND id = @immortal_id
                 FOR UPDATE;
                """, connection, transaction))
            {
                state.Parameters.AddWithValue("character_id", participant.CharacterId);
                state.Parameters.AddWithValue("immortal_id", participant.ImmortalId);
                await using var reader = await state.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                    throw new InvalidOperationException("Battle snapshot Immortal is no longer owned by its participant.");
                currentLevel = reader.GetInt16(0);
                currentExperience = reader.GetInt64(1);
            }

            var newExperience = checked(currentExperience + participant.Amount);
            var newLevel = currentLevel;
            while (newLevel < 100 && newExperience >= ExperienceRequiredForNextLevel(newLevel))
                newLevel++;

            await using var update = new NpgsqlCommand("""
                UPDATE character_immortals
                   SET experience = @experience, level = @level
                 WHERE character_id = @character_id AND id = @immortal_id;
                """, connection, transaction);
            update.Parameters.AddWithValue("experience", newExperience);
            update.Parameters.AddWithValue("level", newLevel);
            update.Parameters.AddWithValue("character_id", participant.CharacterId);
            update.Parameters.AddWithValue("immortal_id", participant.ImmortalId);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Immortal disappeared during experience progression.");
            awarded.Add(new ImmortalExperienceAward(
                battleReportId, participant.CharacterId, participant.ImmortalId, participant.Amount));
        }

        await transaction.CommitAsync(cancellationToken);
        return awarded;
    }

    // Total XP required to advance from the supplied level; provisional slow curve.
    private static long ExperienceRequiredForNextLevel(short currentLevel) =>
        checked(100L * currentLevel * currentLevel);

    private static void AddParticipants(
        string snapshot, Guid characterId, bool won,
        ICollection<(Guid CharacterId, Guid ImmortalId, long Amount)> participants)
    {
        using var document = JsonDocument.Parse(snapshot);
        if (!document.RootElement.TryGetProperty("immortals", out var immortals)
            || immortals.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Battle snapshot does not contain an Immortal formation.");

        var amount = ParticipationExperience + (won ? VictoryBonusExperience : 0);
        foreach (var immortal in immortals.EnumerateArray())
        {
            if (!immortal.TryGetProperty("id", out var idElement))
                throw new InvalidOperationException("Battle snapshot contains an Immortal without an id.");
            var value = idElement.GetString();
            if (value is null || !value.StartsWith("immortal:", StringComparison.Ordinal)
                || !Guid.TryParse(value["immortal:".Length..], out var immortalId))
                throw new InvalidOperationException("Battle snapshot contains an invalid Immortal id.");
            participants.Add((characterId, immortalId, amount));
        }
    }
}
