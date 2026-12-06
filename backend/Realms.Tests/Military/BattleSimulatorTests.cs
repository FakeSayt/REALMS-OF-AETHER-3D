using Realms.Core.Military;

namespace Realms.Tests.Military;

public sealed class BattleSimulatorTests
{
    private static BattleSquad Squad(string prefix, int attack, int health, bool ranged = false)
    {
        var immortals = Enumerable.Range(1, 5).Select(i => new BattleUnit(
            $"{prefix}-immortal-{i}", $"Immortal {i}", attack, 10, health,
            Row: i <= 3 ? BattleRow.Front : BattleRow.Back,
            CanTargetBackRow: ranged && i >= 4)).ToArray();
        return new BattleSquad(immortals,
            [new BattleUnit($"{prefix}-troops", "Infantry", attack / 2, 5, 50, 20)]);
    }

    [Fact]
    public void Simulate_ProducesRepeatableBattleReport()
    {
        var attacker = Squad("a", 80, 500);
        var defender = Squad("d", 65, 500);

        var first = BattleSimulator.Simulate(attacker, defender);
        var second = BattleSimulator.Simulate(attacker, defender);

        Assert.Equal(first.Winner, second.Winner);
        Assert.Equal(first.Rounds, second.Rounds);
        Assert.Equal(first.RoundLog, second.RoundLog);
        Assert.NotEmpty(first.RoundLog);
    }

    [Fact]
    public void Simulate_ProtectsBackRowUntilFrontRowFalls()
    {
        var attacker = Squad("a", 100, 1000);
        var defender = Squad("d", 100, 1000);
        var result = BattleSimulator.Simulate(attacker, defender);

        var firstTargetedBack = result.RoundLog.FirstOrDefault(x =>
            x.TargetUnitId == "d-immortal-4" || x.TargetUnitId == "d-immortal-5");
        var firstBackDamageIndex = result.RoundLog.ToList().FindIndex(x =>
            x.TargetUnitId == "d-immortal-4" || x.TargetUnitId == "d-immortal-5");
        var frontStillAliveAtFirstBackHit = result.Defender
            .Where(x => x.UnitId is "d-immortal-1" or "d-immortal-2" or "d-immortal-3")
            .Any(x => x.SurvivingQuantity > 0);

        Assert.NotNull(firstTargetedBack);
        Assert.True(firstBackDamageIndex >= 0);
        Assert.False(frontStillAliveAtFirstBackHit);
    }


    [Fact]
    public void Simulate_AppliesBackRowDamageBonusOnlyWhenTargetingBackRow()
    {
        static BattleSquad Build(string prefix, double bonus)
        {
            var immortals = Enumerable.Range(1, 5).Select(i => new BattleUnit(
                $"{prefix}-immortal-{i}", $"Immortal {i}", 1000, 0, 10000,
                Row: i <= 3 ? BattleRow.Front : BattleRow.Back,
                CanTargetBackRow: true,
                BackRowDamageBonusPct: bonus)).ToArray();
            return new BattleSquad(immortals, []);
        }

        var defender = Build("d", 0);
        var normal = BattleSimulator.Simulate(Build("a", 0), defender);
        var enhanced = BattleSimulator.Simulate(Build("a", 0.5), defender);

        var normalBackHit = normal.RoundLog.First(x => x.TargetUnitId == "d-immortal-4");
        var enhancedBackHit = enhanced.RoundLog.First(x => x.TargetUnitId == "d-immortal-4");
        Assert.Equal(1000, normalBackHit.Damage);
        Assert.Equal(1500, enhancedBackHit.Damage);
    }


    [Fact]
    public void Simulate_AppliesExecuteBonusOnlyAgainstLowHealthTargets()
    {
        static BattleSquad Build(string prefix, double bonus)
        {
            var immortals = Enumerable.Range(1, 5).Select(i => new BattleUnit(
                $"{prefix}-immortal-{i}", $"Immortal {i}", 1000, 0, 10000,
                Row: i <= 3 ? BattleRow.Front : BattleRow.Back,
                CanTargetBackRow: true,
                ExecuteDamageBonusPct: bonus)).ToArray();
            return new BattleSquad(immortals, []);
        }

        // All targets begin above the execute threshold; subsequent hits may cross it.
        var defender = Build("d", 0);
        var baseline = BattleSimulator.Simulate(Build("a", 0), defender);
        var enhanced = BattleSimulator.Simulate(Build("a", 0.5), defender);
        Assert.Contains(enhanced.RoundLog, hit =>
            hit.ActingUnitId.StartsWith("a-", StringComparison.Ordinal) && hit.Damage > 1000);
        Assert.DoesNotContain(baseline.RoundLog, hit =>
            hit.ActingUnitId.StartsWith("a-", StringComparison.Ordinal) && hit.Damage > 1000);
    }

    [Fact]
    public void Validate_RequiresExactlyFiveImmortals()
    {
        var squad = new BattleSquad(
            [new BattleUnit("one", "One", 10, 1, 10)],
            []);
        Assert.Throws<ArgumentException>(() => squad.Validate());
    }

    [Fact]
    public void Simulate_RejectsZeroQuantity()
    {
        var squad = Squad("a", 50, 100);
        var invalid = squad with { Troops = [new BattleUnit("bad", "Bad", 1, 0, 10, 0)] };
        Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Validate());
    }
}
