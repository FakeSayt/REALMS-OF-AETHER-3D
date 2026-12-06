using Realms.Core.Economy;

namespace Realms.Core.Research;

public sealed record ResearchQuote(
    int TargetLevel,
    ResourceCost Cost,
    TimeSpan Duration);

/// <summary>Deterministic, server-side quote calculation for Academy research.</summary>
public static class ResearchCalculator
{
    public static ResearchQuote Calculate(
        int currentLevel,
        int maxLevel,
        ResourceCost baseCost,
        TimeSpan baseDuration)
    {
        ArgumentNullException.ThrowIfNull(baseCost);
        if (maxLevel is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(maxLevel));
        if (currentLevel < 0 || currentLevel >= maxLevel)
            throw new ArgumentOutOfRangeException(nameof(currentLevel));
        if (baseDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(baseDuration));

        var target = currentLevel + 1;
        var multiplier = (decimal)Math.Pow(target, 1.7d);
        var seconds = baseDuration.TotalSeconds * Math.Pow(target, 1.85d);
        if (!double.IsFinite(seconds) || seconds <= 0)
            throw new InvalidOperationException("Calculated research duration is invalid.");

        return new ResearchQuote(target, baseCost.Scale(multiplier),
            TimeSpan.FromSeconds(Math.Ceiling(seconds)));
    }
}
