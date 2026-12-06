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
    BattleReportService reports, BattleCasualtyService casualties,
    ImmortalExperienceService? experience = null)
{
    private sealed record MarchHeader(Guid CharacterId, Guid RealmId, Guid? DragonId, Guid TargetObjectId, string Mission, int Q, int R, DateTimeOffset JourneyStartedAt);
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
            attackerMarchId, accountId, cancellationToken);
        if (attacker is null)
            throw new MarchBattleRequestException("attacker_march_not_found", "Attacking March was not found, is not owned by this account, or has not arrived at its destination.");

        var defender = await LoadMarchAsync(connection, transaction, defenderCharacterId,
            defenderMarchId, null, cancellationToken);
        if (defender is null)
            throw new MarchBattleRequestException("defender_march_not_found", "Defending March was not found or has not arrived at its destination.");
        if (attacker.Header.RealmId != defender.Header.RealmId)
            throw new MarchBattleRequestException("different_realm", "Both Marches must belong to the same realm.");
        if (attacker.Header.Q != defender.Header.Q || attacker.Header.R != defender.Header.R)
            throw new MarchBattleRequestException("marches_not_co_located", "Both Marches must be at the same world-map hex before combat.");

        var result = BattleSimulator.Simulate(attacker.Squad, defender.Squad);

        try
        {
            var reportId = await reports.SaveAsync("pvp", attackerCharacterId, attackerMarchId,
                defenderCharacterId, defenderMarchId, "march", defenderMarchId.ToString(),
                idempotencyKey, attacker.Squad, defender.Squad, result, cancellationToken);
            await casualties.ApplyAsync(reportId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await (experience ?? new ImmortalExperienceService(dataSource))
                .AwardBattleExperienceAsync(reportId, cancellationToken);
            return reportId;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new MarchBattleRequestException("march_changed", "A March changed while the battle was being recorded. Retry the battle.");
        }
    }

    public async Task<Guid> ResolveMonsterAsync(
        Guid accountId, Guid characterId, Guid marchId, Guid monsterObjectId,
        string idempotencyKey, CancellationToken cancellationToken = default)
    {
        var key = idempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128)
            throw new MarchBattleRequestException("invalid_idempotency_key", "A valid idempotency key is required.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var ownership = new NpgsqlCommand("""
            SELECT 1 FROM player_characters
             WHERE id = @character_id AND account_id = @account_id AND deleted_at IS NULL;
            """, connection, transaction))
        {
            ownership.Parameters.AddWithValue("character_id", characterId);
            ownership.Parameters.AddWithValue("account_id", accountId);
            if (await ownership.ExecuteScalarAsync(cancellationToken) is null)
                throw new MarchBattleRequestException("attacker_march_not_found",
                    "Attacking character was not found or is not owned by this account.");
        }

        var existing = await FindMonsterReportAsync(connection, transaction,
            characterId, marchId, monsterObjectId, key, cancellationToken);
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            await casualties.ApplyAsync(existing.Value.ReportId, cancellationToken);
            if (existing.Value.Winner == "attacker")
                await GrantMonsterRewardsAsync(characterId, monsterObjectId, existing.Value.ReportId, cancellationToken);
            await (experience ?? new ImmortalExperienceService(dataSource))
                .AwardBattleExperienceAsync(existing.Value.ReportId, cancellationToken);
            return existing.Value.ReportId;
        }

        var attacker = await LoadMarchAsync(connection, transaction, characterId,
            marchId, accountId, cancellationToken);
        if (attacker is null)
            throw new MarchBattleRequestException("attacker_march_not_found",
                "Attacking March was not found or has not arrived at its destination.");
        if (attacker.Header.TargetObjectId != monsterObjectId
            || attacker.Header.Mission is not ("attack" or "hunt"))
            throw new MarchBattleRequestException("invalid_monster_target",
                "This March was not dispatched to this monster for an attack or hunt.");

        // Recheck idempotency immediately after acquiring the March row lock.
        // A concurrent retry may have completed while this request was waiting.
        existing = await FindMonsterReportAsync(connection, transaction,
            characterId, marchId, monsterObjectId, key, cancellationToken);
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            await casualties.ApplyAsync(existing.Value.ReportId, cancellationToken);
            if (existing.Value.Winner == "attacker")
                await GrantMonsterRewardsAsync(characterId, monsterObjectId, existing.Value.ReportId, cancellationToken);
            await (experience ?? new ImmortalExperienceService(dataSource))
                .AwardBattleExperienceAsync(existing.Value.ReportId, cancellationToken);
            return existing.Value.ReportId;
        }

        await using (var priorJourneyBattle = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM battle_reports
                 WHERE attacker_march_id = @march_id
                   AND target_type = 'monster'
                   AND target_id = @monster_id
                   AND created_at >= @journey_started_at
            );
            """, connection, transaction))
        {
            priorJourneyBattle.Parameters.AddWithValue("march_id", marchId);
            priorJourneyBattle.Parameters.AddWithValue("monster_id", monsterObjectId.ToString());
            priorJourneyBattle.Parameters.AddWithValue("journey_started_at", attacker.Header.JourneyStartedAt);
            if ((bool)(await priorJourneyBattle.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new MarchBattleRequestException("journey_already_fought",
                    "This March has already fought this monster during the current journey.");
        }



        string monsterName;
        int monsterLevel;
        await using (var monster = new NpgsqlCommand("""
            SELECT display_name, level
              FROM world_objects
             WHERE id = @monster_id AND realm_id = @realm_id
               AND object_type = 'monster' AND state = 'active'
               AND q = @q AND r = @r
             FOR NO KEY UPDATE;
            """, connection, transaction))
        {
            monster.Parameters.AddWithValue("monster_id", monsterObjectId);
            monster.Parameters.AddWithValue("realm_id", attacker.Header.RealmId);
            monster.Parameters.AddWithValue("q", attacker.Header.Q);
            monster.Parameters.AddWithValue("r", attacker.Header.R);
            await using var reader = await monster.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new MarchBattleRequestException("monster_not_found",
                    "Monster is not active at this March's destination.");
            monsterName = reader.GetString(0);
            monsterLevel = reader.GetInt16(1);
        }

        var defender = CreateMonsterSquad(monsterObjectId, monsterName, monsterLevel);
        var result = BattleSimulator.Simulate(attacker.Squad, defender);

        // Keep the March and monster row locks until the immutable report and
        // casualty application are committed. LoadMarch/monster use NO KEY UPDATE,
        // which remains compatible with the report foreign-key KEY SHARE checks.
        var reportId = await reports.SaveAsync("pve", characterId, marchId,
            null, null, "monster", monsterObjectId.ToString(), key,
            attacker.Squad, defender, result, cancellationToken);
        await VerifyMonsterReportAsync(reportId, characterId, marchId,
            monsterObjectId, cancellationToken);
        await casualties.ApplyAsync(reportId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (result.Winner == BattleSide.Attacker)
            await GrantMonsterRewardsAsync(characterId, monsterObjectId, reportId, cancellationToken);
        await (experience ?? new ImmortalExperienceService(dataSource))
            .AwardBattleExperienceAsync(reportId, cancellationToken);

        return reportId;
    }

    private static async Task<(Guid ReportId, string Winner)?> FindMonsterReportAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, Guid marchId, Guid monsterObjectId, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT id, winner_side, target_type, target_id, attacker_march_id
              FROM battle_reports
             WHERE attacker_character_id = @character_id
               AND idempotency_key = @key
             LIMIT 1;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("key", idempotencyKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        if (reader.IsDBNull(2) || reader.GetString(2) != "monster"
            || reader.IsDBNull(3) || reader.GetString(3) != monsterObjectId.ToString()
            || reader.IsDBNull(4) || reader.GetGuid(4) != marchId)
            throw new MarchBattleRequestException("idempotency_key_reused",
                "This idempotency key was already used for a different battle target.");
        return (reader.GetGuid(0), reader.GetString(1));
    }

    private async Task VerifyMonsterReportAsync(
        Guid reportId, Guid characterId, Guid marchId, Guid monsterObjectId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT attacker_character_id, attacker_march_id, target_type, target_id
              FROM battle_reports
             WHERE id = @report_id;
            """, connection);
        command.Parameters.AddWithValue("report_id", reportId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)
            || reader.GetGuid(0) != characterId
            || reader.IsDBNull(1) || reader.GetGuid(1) != marchId
            || reader.IsDBNull(2) || reader.GetString(2) != "monster"
            || reader.IsDBNull(3) || reader.GetString(3) != monsterObjectId.ToString())
            throw new MarchBattleRequestException("idempotency_key_reused",
                "This idempotency key was already used for a different battle.");
    }

    private async Task GrantMonsterRewardsAsync(
        Guid characterId, Guid monsterObjectId, Guid reportId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int level;
        await using (var monster = new NpgsqlCommand("""
            SELECT level FROM world_objects
             WHERE id = @monster_id AND object_type = 'monster'
             FOR UPDATE;
            """, connection, transaction))
        {
            monster.Parameters.AddWithValue("monster_id", monsterObjectId);
            var value = await monster.ExecuteScalarAsync(cancellationToken);
            if (value is null)
                throw new MarchBattleRequestException("monster_not_found", "Monster reward target no longer exists.");
            level = Convert.ToInt32(value);
        }

        await using (var claim = new NpgsqlCommand("""
            INSERT INTO monster_reward_claims (monster_object_id, report_id, character_id)
            VALUES (@monster_id, @report_id, @character_id)
            ON CONFLICT DO NOTHING
            RETURNING monster_object_id;
            """, connection, transaction))
        {
            claim.Parameters.AddWithValue("monster_id", monsterObjectId);
            claim.Parameters.AddWithValue("report_id", reportId);
            claim.Parameters.AddWithValue("character_id", characterId);
            var claimed = await claim.ExecuteScalarAsync(cancellationToken);
            await using var depleted = new NpgsqlCommand("""
                UPDATE world_objects SET state = 'depleted'
                 WHERE id = @monster_id AND object_type = 'monster';
                """, connection, transaction);
            depleted.Parameters.AddWithValue("monster_id", monsterObjectId);
            await depleted.ExecuteNonQueryAsync(cancellationToken);

            // A previous report already claimed this unique monster spawn.
            if (claimed is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }
        }

        var rewards = new List<(string ResourceType, long Amount)>();
        await using (var rules = new NpgsqlCommand("""
            SELECT resource_type, amount_per_level
              FROM monster_loot_rules
             WHERE enabled = TRUE
             ORDER BY resource_type;
            """, connection, transaction))
        {
            await using var reader = await rules.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rewards.Add((reader.GetString(0),
                    checked(reader.GetInt64(1) * level)));
        }

        foreach (var reward in rewards)
        {
            await using var ledger = new NpgsqlCommand("""
                INSERT INTO resource_transactions
                    (character_id, resource_type, delta, reason, reference_id, idempotency_key)
                VALUES
                    (@character_id, @resource_type, @amount,
                     'monster_defeat_reward', @report_id, @idempotency_key)
                ON CONFLICT (idempotency_key) DO NOTHING
                RETURNING id;
                """, connection, transaction);
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource_type", reward.ResourceType);
            ledger.Parameters.AddWithValue("amount", reward.Amount);
            ledger.Parameters.AddWithValue("report_id", reportId);
            ledger.Parameters.AddWithValue("idempotency_key",
                $"monster_reward:{reportId:N}:{reward.ResourceType}");
            var ledgerId = await ledger.ExecuteScalarAsync(cancellationToken);
            if (ledgerId is null) continue;

            await using var balance = new NpgsqlCommand("""
                UPDATE character_resources
                   SET amount = amount + @amount, updated_at = now()
                 WHERE character_id = @character_id
                   AND resource_type = @resource_type;
                """, connection, transaction);
            balance.Parameters.AddWithValue("amount", reward.Amount);
            balance.Parameters.AddWithValue("character_id", characterId);
            balance.Parameters.AddWithValue("resource_type", reward.ResourceType);
            if (await balance.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Monster reward resource wallet is missing.");
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static BattleSquad CreateMonsterSquad(Guid monsterId, string name, int level)
    {
        var units = new List<BattleUnit>(5);
        for (var slot = 1; slot <= 5; slot++)
        {
            var backRow = slot > 3;
            units.Add(new BattleUnit(
                $"monster:{monsterId:N}:{slot}",
                slot == 1 ? name + " Alpha" : name + " Guard",
                checked(24 + level * 13 + slot * 2),
                checked(14 + level * 9),
                checked(220 + level * 125),
                backRow ? 1 : 2,
                backRow ? BattleRow.Back : BattleRow.Front,
                slot == 5));
        }
        var squad = new BattleSquad(units, Array.Empty<BattleUnit>());
        squad.Validate();
        return squad;
    }

    private static async Task<LoadedMarch?> LoadMarchAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid characterId, Guid marchId, Guid? accountId,
        CancellationToken cancellationToken)
    {
        await using var headerCommand = new NpgsqlCommand("""
            SELECT pc.realm_id, cm.dragon_id, j.target_object_id, j.mission, j.target_q, j.target_r, j.started_at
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
             FOR NO KEY UPDATE OF cm;
            """, connection, transaction);
        headerCommand.Parameters.AddWithValue("march_id", marchId);
        headerCommand.Parameters.AddWithValue("character_id", characterId);
        headerCommand.Parameters.Add("account_id", NpgsqlTypes.NpgsqlDbType.Uuid).Value = (object?)accountId ?? DBNull.Value;
        await using var headerReader = await headerCommand.ExecuteReaderAsync(cancellationToken);
        if (!await headerReader.ReadAsync(cancellationToken)) return null;
        var header = new MarchHeader(characterId, headerReader.GetGuid(0),
            headerReader.IsDBNull(1) ? null : headerReader.GetGuid(1),
            headerReader.GetGuid(2), headerReader.GetString(3),
            headerReader.GetInt32(4), headerReader.GetInt32(5),
            headerReader.GetFieldValue<DateTimeOffset>(6));
        await headerReader.DisposeAsync();

        var immortals = new List<BattleUnit>();
        await using (var immortalCommand = new NpgsqlCommand("""
            SELECT mi.slot_position, ci.id, idf.display_name,
                   idf.base_attack, idf.base_defense, idf.base_health, ci.level,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM character_immortal_skills owned
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE owned.character_id = ci.character_id
                          AND owned.immortal_id = ci.id
                          AND skill.effect_key = 'attack_pct'
                          AND skill.unlock_immortal_level <= ci.level
                   ), 0)::numeric(8,4) AS attack_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM character_immortal_skills owned
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE owned.character_id = ci.character_id
                          AND owned.immortal_id = ci.id
                          AND skill.effect_key = 'defense_pct'
                          AND skill.unlock_immortal_level <= ci.level
                   ), 0)::numeric(8,4) AS defense_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM character_immortal_skills owned
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE owned.character_id = ci.character_id
                          AND owned.immortal_id = ci.id
                          AND skill.effect_key = 'health_pct'
                          AND skill.unlock_immortal_level <= ci.level
                   ), 0)::numeric(8,4) AS health_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM character_immortal_skills owned
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE owned.character_id = ci.character_id
                          AND owned.immortal_id = ci.id
                          AND skill.effect_key = 'back_row_damage_pct'
                          AND skill.unlock_immortal_level <= ci.level
                   ),  0)::numeric(8,4) AS back_row_damage_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM character_immortal_skills owned
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE owned.character_id = ci.character_id
                          AND owned.immortal_id = ci.id
                          AND skill.effect_key = 'execute_damage_pct'
                          AND skill.unlock_immortal_level <= ci.level
                   ), 0)::numeric(8,4) AS execute_damage_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM march_immortal_slots aura_slot
                         JOIN character_immortal_skills owned
                           ON owned.character_id = aura_slot.character_id
                          AND owned.immortal_id = aura_slot.immortal_id
                         JOIN character_immortals aura_immortal
                           ON aura_immortal.id = owned.immortal_id
                          AND aura_immortal.character_id = owned.character_id
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE aura_slot.march_id = mi.march_id
                          AND aura_slot.character_id = mi.character_id
                          AND skill.effect_key = 'ally_attack_pct'
                          AND skill.unlock_immortal_level <= aura_immortal.level
                   ), 0)::numeric(8,4) AS ally_attack_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM march_immortal_slots aura_slot
                         JOIN character_immortal_skills owned
                           ON owned.character_id = aura_slot.character_id
                          AND owned.immortal_id = aura_slot.immortal_id
                         JOIN character_immortals aura_immortal
                           ON aura_immortal.id = owned.immortal_id
                          AND aura_immortal.character_id = owned.character_id
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE aura_slot.march_id = mi.march_id
                          AND aura_slot.character_id = mi.character_id
                          AND skill.effect_key = 'ally_defense_pct'
                          AND skill.unlock_immortal_level <= aura_immortal.level
                   ), 0)::numeric(8,4) AS ally_defense_bonus_pct,
                   COALESCE((
                       SELECT SUM(skill.effect_per_level * owned.level)
                         FROM march_immortal_slots aura_slot
                         JOIN character_immortal_skills owned
                           ON owned.character_id = aura_slot.character_id
                          AND owned.immortal_id = aura_slot.immortal_id
                         JOIN character_immortals aura_immortal
                           ON aura_immortal.id = owned.immortal_id
                          AND aura_immortal.character_id = owned.character_id
                         JOIN immortal_skill_definitions skill ON skill.id = owned.skill_id
                        WHERE aura_slot.march_id = mi.march_id
                          AND aura_slot.character_id = mi.character_id
                          AND skill.effect_key = 'ally_health_pct'
                          AND skill.unlock_immortal_level <= aura_immortal.level
                   ), 0)::numeric(8,4) AS ally_health_bonus_pct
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
                var levelScale = 1d + (level - 1) * 0.05d;
                // Stat and back-row damage bonuses are applied server-side. Healing,
                // execute and team-aura effects remain future simulator work.
                var attackScale = levelScale * (1d + (double)reader.GetDecimal(7) + (double)reader.GetDecimal(12));
                var defenseScale = levelScale * (1d + (double)reader.GetDecimal(8) + (double)reader.GetDecimal(13));
                var healthScale = levelScale * (1d + (double)reader.GetDecimal(9) + (double)reader.GetDecimal(14));
                var slot = reader.GetInt16(0);
                immortals.Add(new BattleUnit(
                    $"immortal:{reader.GetGuid(1)}", reader.GetString(2),
                    Scale(reader.GetInt32(3), attackScale), Scale(reader.GetInt32(4), defenseScale),
                    Scale(reader.GetInt32(5), healthScale), 1,
                    slot <= 3 ? BattleRow.Front : BattleRow.Back,
                    BackRowDamageBonusPct: (double)reader.GetDecimal(10),
                    ExecuteDamageBonusPct: (double)reader.GetDecimal(11)));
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
