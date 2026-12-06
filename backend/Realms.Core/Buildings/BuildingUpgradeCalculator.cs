using Realms.Core.Economy;

namespace Realms.Core.Buildings;

public sealed record BuildingUpgradeQuote(
    int TargetLevel,
    ResourceCost Cost,
    TimeSpan Duration);

/// <summary>
/// Deterministic quote calculator. The API must persist the quote and spend
/// resources in one database transaction when the player starts an upgrade.
/// </summary>
public static class BuildingUpgradeCalculator
{
    public static BuildingUpgradeQuote Calculate(
        int currentLevel,
        int maxLevel,
        ResourceCost baseCost,
        TimeSpan baseDuration)
    {
        ArgumentNullException.ThrowIfNull(baseCost);

        if (maxLevel is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLevel), "Building maximum level must be between 1 and 50.");
        }

        if (currentLevel < 0 || currentLevel >= maxLevel)
        {
            throw new ArgumentOutOfRangeException(nameof(currentLevel), "Building is already at maximum level or has an invalid level.");
        }

        if (baseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(baseDuration), "Base duration must be positive.");
        }

        var targetLevel = currentLevel + 1;
        var costMultiplier = (decimal)Math.Pow(targetLevel, 1.65d);
        var timeMultiplier = Math.Pow(targetLevel, 1.8d);

        var durationSeconds = baseDuration.TotalSeconds * timeMultiplier;
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0)
        {
            throw new InvalidOperationException("Calculated building duration is invalid.");
        }

        return new BuildingUpgradeQuote(
            targetLevel,
            baseCost.Scale(costMultiplier),
            TimeSpan.FromSeconds(Math.Ceiling(durationSeconds)));
    }
}
