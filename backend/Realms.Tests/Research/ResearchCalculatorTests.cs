using Realms.Core.Economy;
using Realms.Core.Research;

namespace Realms.Tests.Research;

public sealed class ResearchCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsNextLevelAndIncreasingCostAndDuration()
    {
        var baseCost = new ResourceCost(100, 80, 40, 20);
        var quote = ResearchCalculator.Calculate(1, 10, baseCost, TimeSpan.FromSeconds(60));

        Assert.Equal(2, quote.TargetLevel);
        Assert.True(quote.Cost.Food > baseCost.Food);
        Assert.True(quote.Duration > TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void Calculate_LevelOneMatchesBaseCostAndDuration()
    {
        var baseCost = new ResourceCost(100, 80, 40, 20);
        var quote = ResearchCalculator.Calculate(0, 10, baseCost, TimeSpan.FromSeconds(60));

        Assert.Equal(1, quote.TargetLevel);
        Assert.Equal(baseCost, quote.Cost);
        Assert.Equal(TimeSpan.FromSeconds(60), quote.Duration);
    }

    [Fact]
    public void Calculate_RejectsResearchAtMaximumLevel()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ResearchCalculator.Calculate(10, 10, new ResourceCost(1, 1, 1, 1), TimeSpan.FromSeconds(1)));
    }
}
