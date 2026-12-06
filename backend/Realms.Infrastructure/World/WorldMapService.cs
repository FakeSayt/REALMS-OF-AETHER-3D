using Npgsql;
using Realms.Core.World;

namespace Realms.Infrastructure.World;

public sealed class WorldMapRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record WorldMapTile(int Q, int R, string Terrain);
public sealed record WorldMapObject(
    Guid Id, string Type, string Name, int Q, int R, int Level,
    Guid? OwnerCharacterId, string State, string? ResourceType, long? ResourceAmount);
public sealed record WorldMapSnapshot(
    Guid CharacterId, int CenterQ, int CenterR,
    IReadOnlyList<WorldMapTile> Tiles, IReadOnlyList<WorldMapObject> Objects);
public sealed record MarchOverview(Guid Id, int MarchNumber, string DisplayName, bool IsUnlocked, string Status);
public sealed record GatherResult(Guid JourneyId, Guid WorldObjectId, string ResourceType, long Amount, long RemainingAmount);
public sealed record MarchJourneyState(
    Guid JourneyId, Guid MarchId, string Mission, string State,
    Guid TargetObjectId, string TargetName,
    int OriginQ, int OriginR, int TargetQ, int TargetR, int DistanceHexes,
    DateTimeOffset StartedAt, DateTimeOffset ArrivesAt, DateTimeOffset? ReturnedAt);

/// <summary>
/// Server-authoritative world map and March travel. Arrival is evaluated against
/// database UTC time; a client cannot advance a journey by supplying a timestamp.
/// </summary>
public sealed class WorldMapService(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<MarchOverview>?> GetMarchesAsync(
        Guid accountId, Guid characterId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var marches = new List<MarchOverview>();
        await using var command = new NpgsqlCommand("""
            SELECT m.id, m.march_number, m.display_name, m.is_unlocked, m.status
              FROM character_marches m
              JOIN player_characters c ON c.id = m.character_id
             WHERE m.character_id = @character_id
               AND c.account_id = @account_id AND c.deleted_at IS NULL
             ORDER BY m.march_number;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("account_id", accountId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            marches.Add(new MarchOverview(reader.GetGuid(0), reader.GetInt16(1),
                reader.GetString(2), reader.GetBoolean(3), reader.GetString(4)));
        return marches.Count == 0 ? null : marches;
    }

    public async Task<WorldMapSnapshot?> GetMapAsync(
        Guid accountId, Guid characterId, int radius = 12,
        CancellationToken cancellationToken = default)
    {
        if (radius is < 1 or > 20)
            throw new WorldMapRequestException("invalid_radius", "Map radius must be between 1 and 20.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        int centerQ;
        int centerR;
        Guid realmId;
        await using (var position = new NpgsqlCommand("""
            SELECT p.realm_id, p.q, p.r
              FROM character_world_positions p
              JOIN player_characters c ON c.id = p.character_id
             WHERE p.character_id = @character_id
               AND c.account_id = @account_id AND c.deleted_at IS NULL;
            """, connection))
        {
            position.Parameters.AddWithValue("character_id", characterId);
            position.Parameters.AddWithValue("account_id", accountId);
            await using var reader = await position.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                return null;
            realmId = reader.GetGuid(0);
            centerQ = reader.GetInt32(1);
            centerR = reader.GetInt32(2);
        }

        var tiles = new List<WorldMapTile>();
        await using (var command = new NpgsqlCommand("""
            SELECT q, r, terrain
              FROM world_tiles
             WHERE realm_id = @realm_id
               AND abs(q - @q) <= @radius
               AND abs(r - @r) <= @radius
               AND abs((q - @q) + (r - @r)) <= @radius
             ORDER BY q, r;
            """, connection))
        {
            command.Parameters.AddWithValue("realm_id", realmId);
            command.Parameters.AddWithValue("q", centerQ);
            command.Parameters.AddWithValue("r", centerR);
            command.Parameters.AddWithValue("radius", radius);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                tiles.Add(new WorldMapTile(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)));
        }

        var objects = new List<WorldMapObject>();
        await using (var command = new NpgsqlCommand("""
            SELECT id, object_type, display_name, q, r, level, owner_character_id,
                   state, resource_type, resource_amount
              FROM world_objects
             WHERE realm_id = @realm_id
               AND abs(q - @q) <= @radius
               AND abs(r - @r) <= @radius
               AND abs((q - @q) + (r - @r)) <= @radius
             ORDER BY object_type, level, display_name;
            """, connection))
        {
            command.Parameters.AddWithValue("realm_id", realmId);
            command.Parameters.AddWithValue("q", centerQ);
            command.Parameters.AddWithValue("r", centerR);
            command.Parameters.AddWithValue("radius", radius);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                objects.Add(new WorldMapObject(
                    reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.GetInt32(3), reader.GetInt32(4), reader.GetInt16(5),
                    reader.IsDBNull(6) ? null : reader.GetGuid(6), reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetInt64(9)));
        }

        return new WorldMapSnapshot(characterId, centerQ, centerR, tiles, objects);
    }

    public async Task<MarchJourneyState> DispatchAsync(
        Guid accountId, Guid characterId, Guid marchId, Guid targetObjectId,
        string mission, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedMission = mission?.Trim().ToLowerInvariant();
        if (normalizedMission is not ("attack" or "gather" or "scout" or "reinforce" or "hunt"))
            throw new WorldMapRequestException("invalid_mission", "Mission must be attack, gather, scout, reinforce, or hunt.");
        var key = idempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128)
            throw new WorldMapRequestException("invalid_idempotency_key", "A valid idempotency key is required.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var prior = new NpgsqlCommand("""
            SELECT j.id, j.march_id, j.mission, j.state, j.target_object_id,
                   o.display_name, j.origin_q, j.origin_r, j.target_q, j.target_r,
                   j.distance_hexes, j.started_at, j.arrives_at, j.returned_at,
                   j.character_id, c.account_id, c.deleted_at
              FROM march_journeys j
              JOIN world_objects o ON o.id = j.target_object_id
              JOIN player_characters c ON c.id = j.character_id
             WHERE j.command_idempotency_key = @key;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("key", key);
            await using var reader = await prior.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var existing = ReadJourney(reader);
                var existingCharacterId = reader.GetGuid(14);
                var existingAccountId = reader.GetGuid(15);
                var existingDeletedAt = !reader.IsDBNull(16);
                await reader.CloseAsync();
                if (existingCharacterId != characterId || existingAccountId != accountId
                    || existingDeletedAt || existing.MarchId != marchId
                    || existing.TargetObjectId != targetObjectId
                    || existing.Mission != normalizedMission)
                    throw new WorldMapRequestException("idempotency_key_reused",
                        "This idempotency key was already used for a different March command.");
                await transaction.CommitAsync(cancellationToken);
                return existing;
            }
        }

        Guid realmId;
        int originQ;
        int originR;
        await using (var position = new NpgsqlCommand("""
            SELECT p.realm_id, p.q, p.r
              FROM character_world_positions p
              JOIN player_characters c ON c.id = p.character_id
             WHERE p.character_id = @character_id
               AND c.account_id = @account_id AND c.deleted_at IS NULL
             FOR UPDATE OF c;
            """, connection, transaction))
        {
            position.Parameters.AddWithValue("character_id", characterId);
            position.Parameters.AddWithValue("account_id", accountId);
            await using var reader = await position.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new WorldMapRequestException("character_not_found", "Character was not found.");
            realmId = reader.GetGuid(0);
            originQ = reader.GetInt32(1);
            originR = reader.GetInt32(2);
        }

        await using (var march = new NpgsqlCommand("""
            SELECT status FROM character_marches
             WHERE id = @march_id AND character_id = @character_id
               AND is_unlocked = TRUE
             FOR UPDATE;
            """, connection, transaction))
        {
            march.Parameters.AddWithValue("march_id", marchId);
            march.Parameters.AddWithValue("character_id", characterId);
            var status = await march.ExecuteScalarAsync(cancellationToken) as string;
            if (status is null)
                throw new WorldMapRequestException("march_not_found", "March was not found or is locked.");
            if (status != "idle")
                throw new WorldMapRequestException("march_busy", "This March is already on a mission.");
        }

        await using (var formation = new NpgsqlCommand("""
            SELECT count(*) FROM march_immortal_slots
             WHERE march_id = @march_id AND character_id = @character_id;
            """, connection, transaction))
        {
            formation.Parameters.AddWithValue("march_id", marchId);
            formation.Parameters.AddWithValue("character_id", characterId);
            if (Convert.ToInt32(await formation.ExecuteScalarAsync(cancellationToken)) != 5)
                throw new WorldMapRequestException("incomplete_formation", "A March needs all five Immortal slots filled before dispatch.");
        }

        Guid targetRealm;
        string targetType;
        string targetName;
        int targetQ;
        int targetR;
        await using (var target = new NpgsqlCommand("""
            SELECT realm_id, object_type, display_name, q, r
              FROM world_objects
             WHERE id = @target_id AND state = 'active'
             FOR SHARE;
            """, connection, transaction))
        {
            target.Parameters.AddWithValue("target_id", targetObjectId);
            await using var reader = await target.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new WorldMapRequestException("target_not_found", "World target was not found or is inactive.");
            targetRealm = reader.GetGuid(0);
            targetType = reader.GetString(1);
            targetName = reader.GetString(2);
            targetQ = reader.GetInt32(3);
            targetR = reader.GetInt32(4);
        }
        if (targetRealm != realmId)
            throw new WorldMapRequestException("different_realm", "Target must be in the same realm.");
        if (targetType == "castle" && targetName.Length > 0)
        {
            // Own-castle attacks and reinforcement are prevented; enemy castle targets are valid.
            await using var ownCastle = new NpgsqlCommand("""
                SELECT owner_character_id = @character_id
                  FROM world_objects WHERE id = @target_id;
                """, connection, transaction);
            ownCastle.Parameters.AddWithValue("character_id", characterId);
            ownCastle.Parameters.AddWithValue("target_id", targetObjectId);
            if (normalizedMission == "attack" &&
                (bool)(await ownCastle.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new WorldMapRequestException("invalid_target", "You cannot attack your own castle.");
        }

        var missionValid = normalizedMission switch
        {
            "gather" => targetType == "resource_node",
            "hunt" => targetType == "monster",
            "reinforce" => targetType is "castle" or "fort",
            "attack" => targetType is "monster" or "castle" or "fort" or "capital",
            _ => true
        };
        if (!missionValid)
            throw new WorldMapRequestException("invalid_target", "This mission cannot be used with the selected target.");

        var distance = HexGrid.Distance(originQ, originR, targetQ, targetR);
        if (distance == 0)
            throw new WorldMapRequestException("invalid_target", "Choose a destination outside the castle tile.");
        var now = DateTimeOffset.UtcNow;
        var arrival = now.Add(MarchTravelCalculator.Calculate(distance));

        Guid journeyId;
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO march_journeys
                (realm_id, character_id, march_id, target_object_id, mission,
                 origin_q, origin_r, target_q, target_r, distance_hexes,
                 started_at, arrives_at, command_idempotency_key)
            VALUES
                (@realm_id, @character_id, @march_id, @target_id, @mission,
                 @origin_q, @origin_r, @target_q, @target_r, @distance,
                 @started_at, @arrives_at, @key)
            RETURNING id;
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("realm_id", realmId);
            insert.Parameters.AddWithValue("character_id", characterId);
            insert.Parameters.AddWithValue("march_id", marchId);
            insert.Parameters.AddWithValue("target_id", targetObjectId);
            insert.Parameters.AddWithValue("mission", normalizedMission);
            insert.Parameters.AddWithValue("origin_q", originQ);
            insert.Parameters.AddWithValue("origin_r", originR);
            insert.Parameters.AddWithValue("target_q", targetQ);
            insert.Parameters.AddWithValue("target_r", targetR);
            insert.Parameters.AddWithValue("distance", distance);
            insert.Parameters.AddWithValue("started_at", now);
            insert.Parameters.AddWithValue("arrives_at", arrival);
            insert.Parameters.AddWithValue("key", key);
            journeyId = (Guid)(await insert.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("Journey could not be created."));
        }

        await using (var update = new NpgsqlCommand("""
            UPDATE character_marches SET status = 'marching'
             WHERE id = @march_id AND character_id = @character_id AND status = 'idle';
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("march_id", marchId);
            update.Parameters.AddWithValue("character_id", characterId);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new WorldMapRequestException("march_busy", "March status changed; retry.");
        }

        await transaction.CommitAsync(cancellationToken);
        return new MarchJourneyState(journeyId, marchId, normalizedMission!, "outbound",
            targetObjectId, targetName, originQ, originR, targetQ, targetR,
            distance, now, arrival, null);
    }

    public async Task<MarchJourneyState?> ProcessJourneyAsync(
        Guid accountId, Guid characterId, Guid marchId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT j.id, j.march_id, j.mission, j.state, j.target_object_id,
                   o.display_name, j.origin_q, j.origin_r, j.target_q, j.target_r,
                   j.distance_hexes, j.started_at, j.arrives_at, j.returned_at
              FROM march_journeys j
              JOIN player_characters c ON c.id = j.character_id
              JOIN world_objects o ON o.id = j.target_object_id
             WHERE j.character_id = @character_id AND c.account_id = @account_id
               AND c.deleted_at IS NULL AND j.march_id = @march_id
               AND j.state IN ('outbound', 'at_target', 'returning')
             ORDER BY j.created_at DESC LIMIT 1
             FOR UPDATE OF j;
            """, connection, transaction);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("march_id", marchId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;
        var state = ReadJourney(reader);
        await reader.CloseAsync();

        if (state.State is "outbound" or "returning")
        {
            await using var due = new NpgsqlCommand("""
                UPDATE march_journeys
                   SET state = CASE WHEN state = 'outbound' THEN 'at_target' ELSE 'completed' END,
                       returned_at = CASE WHEN state = 'returning' THEN now() ELSE returned_at END
                 WHERE id = @journey_id AND arrives_at <= now()
                RETURNING state;
                """, connection, transaction);
            due.Parameters.AddWithValue("journey_id", state.JourneyId);
            var newState = await due.ExecuteScalarAsync(cancellationToken) as string;
            if (newState is not null)
            {
                state = state with { State = newState, ReturnedAt = newState == "completed" ? DateTimeOffset.UtcNow : null };
                if (newState == "completed")
                {
                    await using var idle = new NpgsqlCommand("""
                        UPDATE character_marches SET status = 'idle'
                         WHERE id = @march_id AND character_id = @character_id;
                        """, connection, transaction);
                    idle.Parameters.AddWithValue("march_id", marchId);
                    idle.Parameters.AddWithValue("character_id", characterId);
                    await idle.ExecuteNonQueryAsync(cancellationToken);
                }
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return state;
    }

    public async Task<GatherResult> GatherAsync(
        Guid accountId, Guid characterId, Guid marchId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid journeyId;
        Guid worldObjectId;
        string resourceType;
        long remaining;
        await using (var target = new NpgsqlCommand("""
            SELECT j.id, o.id, o.resource_type, o.resource_amount
              FROM march_journeys j
              JOIN player_characters c ON c.id = j.character_id
              JOIN world_objects o ON o.id = j.target_object_id
             WHERE j.character_id = @character_id AND c.account_id = @account_id
               AND c.deleted_at IS NULL AND j.march_id = @march_id
               AND j.state = 'at_target' AND j.mission = 'gather'
               AND o.object_type = 'resource_node'
             ORDER BY j.created_at DESC
             LIMIT 1
             FOR UPDATE OF j, o;
            """, connection, transaction))
        {
            target.Parameters.AddWithValue("character_id", characterId);
            target.Parameters.AddWithValue("account_id", accountId);
            target.Parameters.AddWithValue("march_id", marchId);
            await using var reader = await target.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new WorldMapRequestException("gather_journey_not_ready",
                    "March must arrive at a resource node on a gather mission first.");
            journeyId = reader.GetGuid(0);
            worldObjectId = reader.GetGuid(1);
            if (reader.IsDBNull(2) || reader.IsDBNull(3))
                throw new WorldMapRequestException("resource_node_depleted", "Resource node has no remaining stock.");
            resourceType = reader.GetString(2);
            remaining = reader.GetInt64(3);
        }

        await using (var prior = new NpgsqlCommand("""
            SELECT resource_type, amount, remaining_amount
              FROM march_gather_claims
             WHERE journey_id = @journey_id;
            """, connection, transaction))
        {
            prior.Parameters.AddWithValue("journey_id", journeyId);
            await using var reader = await prior.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var result = new GatherResult(journeyId, worldObjectId,
                    reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2));
                await reader.CloseAsync();
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
        }

        if (remaining <= 0)
            throw new WorldMapRequestException("resource_node_depleted", "Resource node has no remaining stock.");

        const long maxGatherPerJourney = 5000;
        var amount = Math.Min(maxGatherPerJourney, remaining);
        var remainingAfterGather = remaining - amount;

        await using (var updateNode = new NpgsqlCommand("""
            UPDATE world_objects
               SET resource_amount = resource_amount - @amount,
                   state = CASE WHEN resource_amount - @amount = 0 THEN 'depleted' ELSE state END
             WHERE id = @world_object_id AND resource_amount >= @amount;
            """, connection, transaction))
        {
            updateNode.Parameters.AddWithValue("amount", amount);
            updateNode.Parameters.AddWithValue("world_object_id", worldObjectId);
            if (await updateNode.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new WorldMapRequestException("resource_node_depleted", "Resource node stock changed; refresh the map.");
        }

        await using (var claim = new NpgsqlCommand("""
            INSERT INTO march_gather_claims
                (journey_id, character_id, world_object_id, resource_type, amount, remaining_amount)
            VALUES (@journey_id, @character_id, @world_object_id, @resource_type, @amount, @remaining_amount);
            """, connection, transaction))
        {
            claim.Parameters.AddWithValue("journey_id", journeyId);
            claim.Parameters.AddWithValue("character_id", characterId);
            claim.Parameters.AddWithValue("world_object_id", worldObjectId);
            claim.Parameters.AddWithValue("resource_type", resourceType);
            claim.Parameters.AddWithValue("amount", amount);
            claim.Parameters.AddWithValue("remaining_amount", remainingAfterGather);
            await claim.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var ledger = new NpgsqlCommand("""
            INSERT INTO resource_transactions
                (character_id, resource_type, delta, reason, reference_id, idempotency_key)
            VALUES
                (@character_id, @resource_type, @amount, 'world_gather',
                 @journey_id, @idempotency_key);
            """, connection, transaction))
        {
            ledger.Parameters.AddWithValue("character_id", characterId);
            ledger.Parameters.AddWithValue("resource_type", resourceType);
            ledger.Parameters.AddWithValue("amount", amount);
            ledger.Parameters.AddWithValue("journey_id", journeyId);
            ledger.Parameters.AddWithValue("idempotency_key", $"gather:{journeyId:N}");
            await ledger.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var wallet = new NpgsqlCommand("""
            UPDATE character_resources
               SET amount = amount + @amount, updated_at = now()
             WHERE character_id = @character_id AND resource_type = @resource_type;
            """, connection, transaction))
        {
            wallet.Parameters.AddWithValue("amount", amount);
            wallet.Parameters.AddWithValue("character_id", characterId);
            wallet.Parameters.AddWithValue("resource_type", resourceType);
            if (await wallet.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Character resource wallet is missing.");
        }

        await transaction.CommitAsync(cancellationToken);
        return new GatherResult(journeyId, worldObjectId, resourceType, amount, remainingAfterGather);
    }

    public async Task<MarchJourneyState> ReturnAsync(
        Guid accountId, Guid characterId, Guid marchId,
        CancellationToken cancellationToken = default)
    {
        var current = await ProcessJourneyAsync(accountId, characterId, marchId, cancellationToken);
        if (current is null)
            throw new WorldMapRequestException("journey_not_found", "No active journey was found.");
        if (current.State != "at_target")
            throw new WorldMapRequestException("not_at_target", "March can return only after it reaches its destination.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var arrival = now.Add(MarchTravelCalculator.Calculate(current.DistanceHexes));
        await using var command = new NpgsqlCommand("""
            UPDATE march_journeys j
               SET state = 'returning', started_at = @now, arrives_at = @arrival
              FROM player_characters c
             WHERE j.id = @journey_id AND j.character_id = c.id
               AND c.account_id = @account_id AND c.deleted_at IS NULL
               AND j.state = 'at_target'
            RETURNING j.id, j.march_id, j.mission, j.state, j.target_object_id,
                      (SELECT display_name FROM world_objects WHERE id = j.target_object_id),
                      j.origin_q, j.origin_r, j.target_q, j.target_r,
                      j.distance_hexes, j.started_at, j.arrives_at, j.returned_at;
            """, connection, transaction);
        command.Parameters.AddWithValue("journey_id", current.JourneyId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("arrival", arrival);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new WorldMapRequestException("journey_state_changed", "Journey state changed; refresh and retry.");
        var result = ReadJourney(reader);
        await reader.CloseAsync();

        await using (var march = new NpgsqlCommand("""
            UPDATE character_marches SET status = 'returning'
             WHERE id = @march_id AND character_id = @character_id AND status = 'marching';
            """, connection, transaction))
        {
            march.Parameters.AddWithValue("march_id", marchId);
            march.Parameters.AddWithValue("character_id", characterId);
            if (await march.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new WorldMapRequestException("march_state_changed", "March status changed; refresh and retry.");
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static MarchJourneyState ReadJourney(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
            reader.GetGuid(4), reader.GetString(5),
            reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt32(9),
            reader.GetInt32(10), reader.GetFieldValue<DateTimeOffset>(11),
            reader.GetFieldValue<DateTimeOffset>(12),
            reader.IsDBNull(13) ? null : reader.GetFieldValue<DateTimeOffset>(13));
}
