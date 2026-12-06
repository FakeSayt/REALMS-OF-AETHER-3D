using System.Text.Json;
using Npgsql;
using Realms.Core.Military;

namespace Realms.Infrastructure.Military;

public sealed record BattleReportDetail(
    Guid Id, string BattleType, string WinnerSide, short Rounds,
    Guid AttackerCharacterId, Guid? DefenderCharacterId,
    Guid? AttackerMarchId, Guid? DefenderMarchId, short BattleVersion,
    long AttackerPowerRemaining, long DefenderPowerRemaining,
    JsonElement AttackerSnapshot, JsonElement DefenderSnapshot,
    JsonElement RoundLog, DateTimeOffset CreatedAt);

public sealed record BattleReportSummary(
    Guid Id, string BattleType, string WinnerSide, Guid AttackerCharacterId,
    Guid? DefenderCharacterId, int Rounds, DateTimeOffset CreatedAt);

/// <summary>
/// Persists immutable server-calculated battle inputs and outputs. This service is
/// intended to be called by trusted server-side battle resolution, never with a
/// BattleResult supplied by the Unity client.
/// </summary>
public sealed class BattleReportService(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<Guid> SaveAsync(
        string battleType, Guid attackerCharacterId, Guid? attackerMarchId,
        Guid? defenderCharacterId, Guid? defenderMarchId, string? targetType, string? targetId,
        string idempotencyKey, BattleSquad attackerSnapshot, BattleSquad defenderSnapshot,
        BattleResult result, CancellationToken cancellationToken = default)
    {
        var normalizedType = battleType?.Trim().ToLowerInvariant();
        if (normalizedType is not ("pve" or "pvp" or "raid" or "siege" or "world_boss"))
            throw new ArgumentException("Unsupported battle type.", nameof(battleType));
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 128)
            throw new ArgumentException("A valid idempotency key is required.", nameof(idempotencyKey));
        ArgumentNullException.ThrowIfNull(attackerSnapshot);
        ArgumentNullException.ThrowIfNull(defenderSnapshot);
        ArgumentNullException.ThrowIfNull(result);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid realmId;
        await using (var owner = new NpgsqlCommand("""
            SELECT realm_id FROM player_characters
             WHERE id = @character_id AND deleted_at IS NULL
             FOR UPDATE;
            """, connection, transaction))
        {
            owner.Parameters.AddWithValue("character_id", attackerCharacterId);
            var value = await owner.ExecuteScalarAsync(cancellationToken);
            if (value is not Guid id)
                throw new InvalidOperationException("Attacking character was not found.");
            realmId = id;
        }

        if (defenderCharacterId is Guid defenderId)
        {
            await using var opponent = new NpgsqlCommand("""
                SELECT 1 FROM player_characters
                 WHERE id = @character_id AND realm_id = @realm_id AND deleted_at IS NULL;
                """, connection, transaction);
            opponent.Parameters.AddWithValue("character_id", defenderId);
            opponent.Parameters.AddWithValue("realm_id", realmId);
            if (await opponent.ExecuteScalarAsync(cancellationToken) is null)
                throw new InvalidOperationException("Defending character must exist in the same realm.");
        }

        var winner = result.Winner == BattleSide.Attacker ? "attacker" : "defender";
        await using var command = new NpgsqlCommand("""
            INSERT INTO battle_reports
                (realm_id, battle_type, status, winner_side,
                 attacker_character_id, attacker_march_id,
                 defender_character_id, defender_march_id,
                 target_type, target_id, battle_version, rounds,
                 attacker_power_remaining, defender_power_remaining,
                 attacker_snapshot, defender_snapshot, round_log, attacker_unit_results, defender_unit_results, idempotency_key)
            VALUES
                (@realm_id, @battle_type, 'completed', @winner_side,
                 @attacker_character_id, @attacker_march_id,
                 @defender_character_id, @defender_march_id,
                 @target_type, @target_id, 1, @rounds,
                 @attacker_power, @defender_power,
                 @attacker_snapshot::jsonb, @defender_snapshot::jsonb,
                 @round_log::jsonb, @attacker_unit_results::jsonb, @defender_unit_results::jsonb, @idempotency_key)
            ON CONFLICT (attacker_character_id, idempotency_key)
            DO NOTHING
            RETURNING id;
            """, connection, transaction);
        command.Parameters.AddWithValue("realm_id", realmId);
        command.Parameters.AddWithValue("battle_type", normalizedType);
        command.Parameters.AddWithValue("winner_side", winner);
        command.Parameters.AddWithValue("attacker_character_id", attackerCharacterId);
        command.Parameters.AddWithValue("attacker_march_id", (object?)attackerMarchId ?? DBNull.Value);
        command.Parameters.AddWithValue("defender_character_id", (object?)defenderCharacterId ?? DBNull.Value);
        command.Parameters.AddWithValue("defender_march_id", (object?)defenderMarchId ?? DBNull.Value);
        command.Parameters.AddWithValue("target_type", (object?)targetType ?? DBNull.Value);
        command.Parameters.AddWithValue("target_id", (object?)targetId ?? DBNull.Value);
        command.Parameters.AddWithValue("rounds", result.Rounds);
        command.Parameters.AddWithValue("attacker_power", result.AttackerPowerRemaining);
        command.Parameters.AddWithValue("defender_power", result.DefenderPowerRemaining);
        command.Parameters.AddWithValue("attacker_snapshot", JsonSerializer.Serialize(attackerSnapshot, JsonOptions));
        command.Parameters.AddWithValue("defender_snapshot", JsonSerializer.Serialize(defenderSnapshot, JsonOptions));
        command.Parameters.AddWithValue("round_log", JsonSerializer.Serialize(result.RoundLog, JsonOptions));
        command.Parameters.AddWithValue("attacker_unit_results", JsonSerializer.Serialize(result.Attacker, JsonOptions));
        command.Parameters.AddWithValue("defender_unit_results", JsonSerializer.Serialize(result.Defender, JsonOptions));
        command.Parameters.AddWithValue("idempotency_key", idempotencyKey.Trim());
        var insertedId = await command.ExecuteScalarAsync(cancellationToken);
        Guid reportId;
        if (insertedId is Guid newReportId)
        {
            reportId = newReportId;
        }
        else
        {
            await using var existing = new NpgsqlCommand("""
                SELECT id, battle_type, attacker_march_id, defender_character_id,
                       defender_march_id, target_type, target_id
                  FROM battle_reports
                 WHERE attacker_character_id = @attacker_character_id
                   AND idempotency_key = @idempotency_key
                 FOR UPDATE;
                """, connection, transaction);
            existing.Parameters.AddWithValue("attacker_character_id", attackerCharacterId);
            existing.Parameters.AddWithValue("idempotency_key", idempotencyKey.Trim());
            await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Conflicting battle report could not be loaded.");
            var matches = reader.GetString(1) == normalizedType
                && (reader.IsDBNull(2) ? null : reader.GetGuid(2)) == attackerMarchId
                && (reader.IsDBNull(3) ? null : reader.GetGuid(3)) == defenderCharacterId
                && (reader.IsDBNull(4) ? null : reader.GetGuid(4)) == defenderMarchId
                && (reader.IsDBNull(5) ? null : reader.GetString(5)) == targetType
                && (reader.IsDBNull(6) ? null : reader.GetString(6)) == targetId;
            if (!matches)
                throw new InvalidOperationException("Battle idempotency key was already used for a different battle command.");
            reportId = reader.GetGuid(0);
        }

        await transaction.CommitAsync(cancellationToken);
        return reportId;
    }

    public async Task<IReadOnlyList<BattleReportSummary>?> GetHistoryAsync(
        Guid accountId, Guid characterId, int limit = 25,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT br.id, br.battle_type, br.winner_side, br.attacker_character_id,
                   br.defender_character_id, br.rounds, br.created_at
              FROM battle_reports br
             WHERE (br.attacker_character_id = @character_id
                    OR br.defender_character_id = @character_id)
               AND EXISTS (
                   SELECT 1 FROM player_characters pc
                    WHERE pc.id = @character_id AND pc.account_id = @account_id
                      AND pc.deleted_at IS NULL)
             ORDER BY br.created_at DESC
             LIMIT @limit;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var reports = new List<BattleReportSummary>();
        while (await reader.ReadAsync(cancellationToken))
            reports.Add(new BattleReportSummary(reader.GetGuid(0), reader.GetString(1),
                reader.GetString(2), reader.GetGuid(3),
                reader.IsDBNull(4) ? null : reader.GetGuid(4),
                reader.GetInt16(5), reader.GetFieldValue<DateTimeOffset>(6)));
        return reports;
    }

    public async Task<BattleReportDetail?> GetDetailAsync(
        Guid accountId, Guid characterId, Guid reportId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT br.id, br.battle_type, br.winner_side, br.rounds,
                   br.attacker_character_id, br.defender_character_id,
                   br.attacker_march_id, br.defender_march_id,
                   br.battle_version, br.attacker_power_remaining,
                   br.defender_power_remaining, br.attacker_snapshot,
                   br.defender_snapshot, br.round_log, br.created_at
              FROM battle_reports br
             WHERE br.id = @report_id
               AND (br.attacker_character_id = @character_id
                    OR br.defender_character_id = @character_id)
               AND EXISTS (
                   SELECT 1 FROM player_characters pc
                    WHERE pc.id = @character_id AND pc.account_id = @account_id
                      AND pc.deleted_at IS NULL)
            """, connection);
        command.Parameters.AddWithValue("report_id", reportId);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("account_id", accountId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        using var attacker = JsonDocument.Parse(reader.GetString(11));
        using var defender = JsonDocument.Parse(reader.GetString(12));
        using var rounds = JsonDocument.Parse(reader.GetString(13));
        return new BattleReportDetail(
            reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
            reader.GetInt16(3), reader.GetGuid(4),
            reader.IsDBNull(5) ? null : reader.GetGuid(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6),
            reader.IsDBNull(7) ? null : reader.GetGuid(7),
            reader.GetInt16(8), reader.GetInt64(9), reader.GetInt64(10),
            attacker.RootElement.Clone(), defender.RootElement.Clone(),
            rounds.RootElement.Clone(), reader.GetFieldValue<DateTimeOffset>(14));
    }

}
