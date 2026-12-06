namespace Realms.Core.Economy;

/// <summary>Cost for a game action. All values are whole resource units.</summary>
public sealed record ResourceCost
{
    public long Food { get; private init; }
    public long Wood { get; private init; }
    public long Stone { get; private init; }
    public long Gold { get; private init; }

    public ResourceCost(long food, long wood, long stone, long gold)
    {
        Food = Validate(food, nameof(food));
        Wood = Validate(wood, nameof(wood));
        Stone = Validate(stone, nameof(stone));
        Gold = Validate(gold, nameof(gold));
    }

    public ResourceCost Scale(decimal multiplier)
    {
        if (multiplier < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        }

        return new ResourceCost(
            ScaleValue(Food, multiplier),
            ScaleValue(Wood, multiplier),
            ScaleValue(Stone, multiplier),
            ScaleValue(Gold, multiplier));
    }

    public ResourceWallet ApplyTo(ResourceWallet wallet)
    {
        ArgumentNullException.ThrowIfNull(wallet);

        return wallet
            .Spend(ResourceType.Food, Food)
            .Spend(ResourceType.Wood, Wood)
            .Spend(ResourceType.Stone, Stone)
            .Spend(ResourceType.Gold, Gold);
    }

    private static long ScaleValue(long value, decimal multiplier) =>
        checked((long)decimal.Ceiling(value * multiplier));

    private static long Validate(long amount, string parameterName)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Costs cannot be negative.");
        }

        return amount;
    }
}
