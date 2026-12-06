namespace Realms.Core.Military;

public enum BattleRow { Front, Back }
public enum BattleSide { Attacker, Defender }

public sealed record BattleUnit(
    string Id,
    string Name,
    int Attack,
    int Defense,
    int Health,
    long Quantity = 1,
    BattleRow Row = BattleRow.Front,
    bool CanTargetBackRow = false,
    double BackRowDamageBonusPct = 0,
    double ExecuteDamageBonusPct = 0)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name))
            throw new ArgumentException("Battle unit id and name are required.");
        if (Attack <= 0 || Defense < 0 || Health <= 0 || Quantity <= 0
            || double.IsNaN(BackRowDamageBonusPct) || double.IsInfinity(BackRowDamageBonusPct)
            || BackRowDamageBonusPct < 0 || BackRowDamageBonusPct > 2
            || double.IsNaN(ExecuteDamageBonusPct) || double.IsInfinity(ExecuteDamageBonusPct)
            || ExecuteDamageBonusPct < 0 || ExecuteDamageBonusPct > 2)
            throw new ArgumentOutOfRangeException(nameof(Attack), "Battle stats and quantity must be positive (defense may be zero).");
        _ = checked((long)Health * Quantity);
    }
}

public sealed record BattleSquad(
    IReadOnlyList<BattleUnit> Immortals,
    IReadOnlyList<BattleUnit> Troops,
    BattleUnit? Dragon = null)
{
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Immortals);
        ArgumentNullException.ThrowIfNull(Troops);
        if (Immortals.Count != 5)
            throw new ArgumentException("A March must contain exactly five Immortals.");
        if (Immortals.Any(x => x is null) || Troops.Any(x => x is null))
            throw new ArgumentException("Battle squad cannot contain null units.");
        for (var i = 0; i < Immortals.Count; i++)
        {
            Immortals[i].Validate();
            var expected = i < 3 ? BattleRow.Front : BattleRow.Back;
            if (Immortals[i].Row != expected)
                throw new ArgumentException($"Immortal slot {i + 1} must be in the {expected} row.");
        }
        foreach (var troop in Troops) troop.Validate();
        Dragon?.Validate();
        var ids = Immortals.Concat(Troops).Select(x => x.Id).ToList();
        if (Dragon is not null) ids.Add(Dragon.Id);
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new ArgumentException("Battle unit ids must be unique within a squad.");
    }
}

public sealed record BattleUnitResult(
    string UnitId, string Name, long StartingQuantity, long SurvivingQuantity,
    long DamageDealt, long DamageTaken);

public sealed record BattleRoundResult(int Round, string ActingUnitId, string TargetUnitId, long Damage);

public sealed record BattleResult(
    BattleSide Winner, int Rounds, IReadOnlyList<BattleUnitResult> Attacker,
    IReadOnlyList<BattleUnitResult> Defender, IReadOnlyList<BattleRoundResult> RoundLog,
    long AttackerPowerRemaining, long DefenderPowerRemaining);

/// <summary>
/// Deterministic server-side auto-battle. Slots 1-3 are front row, 4-5 back row.
/// Troops are represented as groups; dragon is a separate back-row combatant.
/// </summary>
public static class BattleSimulator
{
    private sealed class State(BattleUnit unit)
    {
        public BattleUnit Unit { get; } = unit;
        public long Hp { get; set; } = checked((long)unit.Health * unit.Quantity);
        public long DamageDealt { get; set; }
        public long DamageTaken { get; set; }
        public long Survivors => Hp <= 0 ? 0 : (Hp + Unit.Health - 1) / Unit.Health;
        public bool Alive => Hp > 0;
    }

    public static BattleResult Simulate(BattleSquad attacker, BattleSquad defender, int maxRounds = 60)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(defender);
        if (maxRounds is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(maxRounds));
        attacker.Validate();
        defender.Validate();

        var a = CreateStates(attacker);
        var d = CreateStates(defender);
        var log = new List<BattleRoundResult>();
        var round = 0;

        while (round < maxRounds && HasLiving(a) && HasLiving(d))
        {
            round++;
            var turns = a.Select(x => (State: x, Side: BattleSide.Attacker))
                .Concat(d.Select(x => (State: x, Side: BattleSide.Defender)))
                .Where(x => x.State.Alive)
                .OrderByDescending(x => x.State.Unit.Attack)
                .ThenBy(x => x.State.Unit.Id, StringComparer.Ordinal)
                .ThenBy(x => x.Side)
                .ToArray();

            foreach (var turn in turns)
            {
                if (!turn.State.Alive) continue;
                var enemies = turn.Side == BattleSide.Attacker ? d : a;
                var target = SelectTarget(enemies, turn.State.Unit);
                if (target is null) break;

                var raw = checked((long)turn.State.Unit.Attack * turn.State.Unit.Quantity);
                var mitigation = (long)Math.Floor(target.Unit.Defense * 0.35d);
                var damage = Math.Max(1L, raw - mitigation);
                if (target.Unit.Row == BattleRow.Back && turn.State.Unit.BackRowDamageBonusPct > 0)
                    damage = checked((long)Math.Floor(damage * (1d + turn.State.Unit.BackRowDamageBonusPct)));
                if (target.Hp <= checked((long)target.Unit.Health * target.Unit.Quantity * 30L) / 100L
                    && turn.State.Unit.ExecuteDamageBonusPct > 0)
                    damage = checked((long)Math.Floor(damage * (1d + turn.State.Unit.ExecuteDamageBonusPct)));
                damage = Math.Min(damage, target.Hp);
                target.Hp -= damage;
                turn.State.DamageDealt += damage;
                target.DamageTaken += damage;
                log.Add(new BattleRoundResult(round, turn.State.Unit.Id, target.Unit.Id, damage));
                if (!HasLiving(a) || !HasLiving(d)) break;
            }
        }

        var aPower = RemainingPower(a);
        var dPower = RemainingPower(d);
        var winner = aPower == dPower
            ? BattleSide.Defender
            : aPower > 0 && dPower == 0 ? BattleSide.Attacker
            : dPower > 0 && aPower == 0 ? BattleSide.Defender
            : aPower > dPower ? BattleSide.Attacker : BattleSide.Defender;

        return new BattleResult(winner, round, ToResults(a), ToResults(d), log, aPower, dPower);
    }

    private static List<State> CreateStates(BattleSquad squad)
    {
        var units = new List<BattleUnit>(5);
        for (var i = 0; i < squad.Immortals.Count; i++)
        {
            var unit = squad.Immortals[i];
            units.Add(unit with { Row = i < 3 ? BattleRow.Front : BattleRow.Back });
        }
        units.AddRange(squad.Troops);
        if (squad.Dragon is not null)
            units.Add(squad.Dragon with { Row = BattleRow.Back, CanTargetBackRow = true });
        return units.Select(x => new State(x)).ToList();
    }

    private static State? SelectTarget(IReadOnlyList<State> enemies, BattleUnit attacker)
    {
        var living = enemies.Where(x => x.Alive).ToArray();
        if (living.Length == 0) return null;
        var front = living.Where(x => x.Unit.Row == BattleRow.Front).ToArray();
        var candidates = attacker.CanTargetBackRow || front.Length == 0
            ? living
            : front;
        return candidates.OrderBy(x => x.Hp).ThenBy(x => x.Unit.Id, StringComparer.Ordinal).First();
    }

    private static bool HasLiving(IEnumerable<State> states) => states.Any(x => x.Alive);
    private static long RemainingPower(IEnumerable<State> states) =>
        states.Sum(x => x.Survivors * (long)(x.Unit.Attack + x.Unit.Defense + x.Unit.Health / 10));

    private static IReadOnlyList<BattleUnitResult> ToResults(IEnumerable<State> states) =>
        states.Select(x => new BattleUnitResult(x.Unit.Id, x.Unit.Name, x.Unit.Quantity,
            x.Survivors, x.DamageDealt, x.DamageTaken)).ToArray();
}
