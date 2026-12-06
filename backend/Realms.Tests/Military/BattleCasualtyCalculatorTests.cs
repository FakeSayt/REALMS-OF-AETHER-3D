using Realms.Core.Military;

namespace Realms.Tests.Military;

public sealed class BattleCasualtyCalculatorTests
{
    [Fact]
    public void Calculate_SplitsLossesIntoWoundedAndDead()
    {
        var result = BattleCasualtyCalculator.Calculate([
            new BattleUnitResult("troop:infantry_t1", "Infantry", 100, 60, 0, 4000)
        ]);

        var casualty = Assert.Single(result);
        Assert.Equal("infantry_t1", casualty.TroopId);
        Assert.Equal(28, casualty.Wounded);
        Assert.Equal(12, casualty.Dead);
        Assert.Equal(40, casualty.TotalLosses);
    }

    [Fact]
    public void Calculate_DoesNotCreateLossesWhenAllTroopsSurvive()
    {
        var casualty = Assert.Single(BattleCasualtyCalculator.Calculate([
            new BattleUnitResult("troop:archer_t1", "Archers", 25, 25, 0, 0)
        ]));
        Assert.Equal(0, casualty.Wounded);
        Assert.Equal(0, casualty.Dead);
    }

    [Fact]
    public void Calculate_RejectsImmortalsAndInvalidRatios()
    {
        Assert.Throws<ArgumentException>(() => BattleCasualtyCalculator.Calculate([
            new BattleUnitResult("immortal:123", "Immortal", 1, 0, 10, 10)
        ]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BattleCasualtyCalculator.Calculate([], 1.5m));
    }
}
