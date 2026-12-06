namespace Realms.Core.Military;

public sealed record TroopCasualty(
    string TroopId, long StartingQuantity, long Survivors,
    long Wounded, long Dead)
{
    public long TotalLosses => checked(Wounded + Dead);
}

/// <summary>
/// Converts simulated troop survivors into hospital wounded and permanent losses.
/// The wounded ratio is a server-owned balance input, not a client-supplied value.
/// Immortals and Dragons are intentionally excluded from troop casualty inventory.
/// </summary>
public static class BattleCasualtyCalculator
{
    public static IReadOnlyList<TroopCasualty> Calculate(
        IReadOnlyList<BattleUnitResult> troopResults, decimal woundedRatio = 0.70m)
    {
        ArgumentNullException.ThrowIfNull(troopResults);
        if (woundedRatio is < 0m or > 1m)
            throw new ArgumentOutOfRangeException(nameof(woundedRatio));

        var results = new List<TroopCasualty>(troopResults.Count);
        foreach (var unit in troopResults)
        {
            if (!unit.UnitId.StartsWith("troop:", StringComparison.Ordinal))
                throw new ArgumentException("Only troop unit results can be processed as troop casualties.", nameof(troopResults));
            if (unit.StartingQuantity < 0 || unit.SurvivingQuantity < 0 ||
                unit.SurvivingQuantity > unit.StartingQuantity)
                throw new ArgumentOutOfRangeException(nameof(troopResults), "Troop quantities are inconsistent.");

            var losses = unit.StartingQuantity - unit.SurvivingQuantity;
            var wounded = (long)decimal.Floor(losses * woundedRatio);
            results.Add(new TroopCasualty(unit.UnitId["troop:".Length..],
                unit.StartingQuantity, unit.SurvivingQuantity, wounded, losses - wounded));
        }
        return results;
    }
}
