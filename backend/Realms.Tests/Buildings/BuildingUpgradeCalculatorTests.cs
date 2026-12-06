using Realms.Core.Buildings;
using Realms.Core.Economy;

namespace Realms.Tests.Buildings;

public sealed class BuildingUpgradeCalculatorTests
{
    [Fact]
    public void Calculate_QuotesNextLevelWithIncreasingCostAndDuration()
    {
        var baseCost = new ResourceCost(100, 50, 25, 10);

        var quote = BuildingUpgradeCalculator.Calculate(
            currentLevel: 1,
            maxLevel: 50,
            baseCost,
            TimeSpan.FromSeconds(10));

        Assert.Equal(2, quote.TargetLevel);
        Assert.True(quote.Cost.Food > baseCost.Food);
        Assert.True(quote.Duration > TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Calculate_RejectsBuildingAlreadyAtMaximumLevel()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BuildingUpgradeCalculator.Calculate(
                currentLevel: 50,
                maxLevel: 50,
                new ResourceCost(1, 1, 1, 1),
                TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Calculate_RejectsMaximumLevelAboveGameLimit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BuildingUpgradeCalculator.Calculate(
                currentLevel: 1,
                maxLevel: 51,
                new ResourceCost(1, 1, 1, 1),
                TimeSpan.FromSeconds(1)));
    }
}
