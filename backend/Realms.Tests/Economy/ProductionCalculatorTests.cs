using Realms.Core.Economy;

namespace Realms.Tests.Economy;

public sealed class ProductionCalculatorTests
{
    [Fact]
    public void Calculate_AccruesResourcesAndPreservesFractions()
    {
        var result = ProductionCalculator.Calculate(
            TimeSpan.FromMinutes(90), TimeSpan.FromHours(4),
            foodPerHour: 100.25m, woodPerHour: 20, stonePerHour: 0, goldPerHour: 10,
            foodRemainder: 0.25m);

        Assert.Equal(150, result.Food);
        Assert.Equal(30, result.Wood);
        Assert.Equal(0, result.Stone);
        Assert.Equal(15, result.Gold);
        Assert.Equal(0.625m, result.FoodRemainder);
    }

    [Fact]
    public void Calculate_CapsOfflineAccrualAtWarehouseLimit()
    {
        var result = ProductionCalculator.Calculate(
            TimeSpan.FromHours(30), TimeSpan.FromHours(8),
            foodPerHour: 100, woodPerHour: 50, stonePerHour: 25, goldPerHour: 10);

        Assert.Equal(800, result.Food);
        Assert.Equal(400, result.Wood);
        Assert.Equal(200, result.Stone);
        Assert.Equal(80, result.Gold);
    }

    [Fact]
    public void Calculate_RejectsInvalidFractionalRemainder()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProductionCalculator.Calculate(
                TimeSpan.FromHours(1), TimeSpan.FromHours(4),
                1, 1, 1, 1, foodRemainder: 1));
    }
}
