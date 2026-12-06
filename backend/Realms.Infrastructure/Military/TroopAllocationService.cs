using Npgsql;

namespace Realms.Infrastructure.Military;

public sealed record TroopAllocationResult(
    Guid CharacterId, string TroopId, string AssignmentType, Guid AssignmentId, long Quantity);

public sealed class TroopAllocationRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Replaces one troop allocation atomically. A character row lock serializes all
/// March/garrison allocation changes; inventory rows are then locked before totals
/// are checked, so the same healthy soldiers cannot be assigned twice.
/// </summary>
public sealed class TroopAllocationService(NpgsqlDataSource dataSource)
{
    public async Task<TroopAllocationResult> SetAsync(
        Guid accountId, Guid characterId, string troopId, string assignmentType,
        Guid assignmentId, long quantity, CancellationToken cancellationToken = default)
    {
        var normalizedTroopId = troopId?.Trim().ToLowerInvariant();
        var normalizedType = assignmentType?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedTroopId) || normalizedTroopId.Length > 64)
            throw new TroopAllocationRequestException("invalid_troop", "Wybierz prawidłowy typ jednostki.");
        if (normalizedType is not ("march" or "garrison"))
            throw new TroopAllocationRequestException("invalid_assignment", "Przydział musi dotyczyć marszu albo garnizonu.");
        if (assignmentId == Guid.Empty)
            throw new TroopAllocationRequestException("invalid_assignment", "Brak identyfikatora marszu lub garnizonu.");
        if (quantity is < 0 or > 100_000_000)
            throw new TroopAllocationRequestException("invalid_quantity", "Liczba jednostek musi wynosić od 0 do 100 000 000.");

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
                throw new TroopAllocationRequestException("character_not_found", "Nie znaleziono postaci.");
        }

        await using (var target = new NpgsqlCommand(normalizedType == "march" ? """
            SELECT EXISTS (SELECT 1 FROM character_marches
             WHERE id = @assignment_id AND character_id = @character_id
               AND is_unlocked = TRUE AND status = 'idle');
            """ : """
            SELECT EXISTS (SELECT 1 FROM character_garrisons
             WHERE id = @assignment_id AND character_id = @character_id);
            """, connection, transaction))
        {
            target.Parameters.AddWithValue("assignment_id", assignmentId);
            target.Parameters.AddWithValue("character_id", characterId);
            if (!(bool)(await target.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new TroopAllocationRequestException("invalid_assignment",
                    "Marsz nie istnieje, nie jest odblokowany albo nie należy do tej postaci.");
        }

        long healthyQuantity;
        await using (var inventory = new NpgsqlCommand("""
            SELECT quantity FROM character_troops
             WHERE character_id = @character_id AND troop_id = @troop_id
             FOR UPDATE;
            """, connection, transaction))
        {
            inventory.Parameters.AddWithValue("character_id", characterId);
            inventory.Parameters.AddWithValue("troop_id", normalizedTroopId);
            var value = await inventory.ExecuteScalarAsync(cancellationToken);
            if (value is null)
                throw new TroopAllocationRequestException("troop_not_found", "Nie znaleziono jednostki w armii.");
            healthyQuantity = (long)value;
        }

        long allocatedElsewhere;
        await using (var allocations = new NpgsqlCommand("""
            SELECT COALESCE(sum(quantity), 0)::bigint
              FROM troop_allocations
             WHERE character_id = @character_id AND troop_id = @troop_id
               AND NOT (assignment_type = @assignment_type AND assignment_id = @assignment_id);
            """, connection, transaction))
        {
            allocations.Parameters.AddWithValue("character_id", characterId);
            allocations.Parameters.AddWithValue("troop_id", normalizedTroopId);
            allocations.Parameters.AddWithValue("assignment_type", normalizedType);
            allocations.Parameters.AddWithValue("assignment_id", assignmentId);
            allocatedElsewhere = (long)(await allocations.ExecuteScalarAsync(cancellationToken) ?? 0L);
        }

        var available = healthyQuantity - allocatedElsewhere;
        if (quantity > available)
            throw new TroopAllocationRequestException("insufficient_unassigned_troops",
                $"Dostępne jednostki: {Math.Max(0, available)}. Pozostałe są już przydzielone do innych oddziałów.");

        if (quantity == 0)
        {
            await using var delete = new NpgsqlCommand("""
                DELETE FROM troop_allocations
                 WHERE character_id = @character_id AND troop_id = @troop_id
                   AND assignment_type = @assignment_type AND assignment_id = @assignment_id;
                """, connection, transaction);
            AddAllocationParameters(delete, characterId, normalizedTroopId, normalizedType, assignmentId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }
        else
        {
            await using var upsert = new NpgsqlCommand("""
                INSERT INTO troop_allocations
                    (character_id, troop_id, assignment_type, assignment_id, quantity)
                VALUES (@character_id, @troop_id, @assignment_type, @assignment_id, @quantity)
                ON CONFLICT (character_id, troop_id, assignment_type, assignment_id)
                DO UPDATE SET quantity = EXCLUDED.quantity;
                """, connection, transaction);
            AddAllocationParameters(upsert, characterId, normalizedTroopId, normalizedType, assignmentId);
            upsert.Parameters.AddWithValue("quantity", quantity);
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new TroopAllocationResult(characterId, normalizedTroopId, normalizedType, assignmentId, quantity);
    }

    private static void AddAllocationParameters(NpgsqlCommand command, Guid characterId,
        string troopId, string assignmentType, Guid assignmentId)
    {
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("troop_id", troopId);
        command.Parameters.AddWithValue("assignment_type", assignmentType);
        command.Parameters.AddWithValue("assignment_id", assignmentId);
    }
}
