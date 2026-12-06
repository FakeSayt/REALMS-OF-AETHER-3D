namespace Realms.Core.Economy;

/// <summary>
/// Immutable resource snapshot. Persistence and concurrent spending are handled
/// by the application/database transaction layer, not by this value object.
/// </summary>
public sealed record ResourceWallet
{
    public long Food { get; private init; }
    public long Wood { get; private init; }
    public long Stone { get; private init; }
    public long Gold { get; private init; }
    public long Crystals { get; private init; }

    public ResourceWallet(long food, long wood, long stone, long gold, long crystals)
    {
        Food = Validate(food, nameof(food));
        Wood = Validate(wood, nameof(wood));
        Stone = Validate(stone, nameof(stone));
        Gold = Validate(gold, nameof(gold));
        Crystals = Validate(crystals, nameof(crystals));
    }

    public long Get(ResourceType type) => type switch
    {
        ResourceType.Food => Food,
        ResourceType.Wood => Wood,
        ResourceType.Stone => Stone,
        ResourceType.Gold => Gold,
        ResourceType.Crystals => Crystals,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown resource type.")
    };

    public ResourceWallet Add(ResourceType type, long amount)
    {
        Validate(amount, nameof(amount));

        return type switch
        {
            ResourceType.Food => this with { Food = checked(Food + amount) },
            ResourceType.Wood => this with { Wood = checked(Wood + amount) },
            ResourceType.Stone => this with { Stone = checked(Stone + amount) },
            ResourceType.Gold => this with { Gold = checked(Gold + amount) },
            ResourceType.Crystals => this with { Crystals = checked(Crystals + amount) },
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown resource type.")
        };
    }

    public ResourceWallet Spend(ResourceType type, long amount)
    {
        Validate(amount, nameof(amount));

        var current = Get(type);
        if (current < amount)
        {
            throw new InvalidOperationException($"Insufficient {type}. Required: {amount}; available: {current}.");
        }

        return type switch
        {
            ResourceType.Food => this with { Food = Food - amount },
            ResourceType.Wood => this with { Wood = Wood - amount },
            ResourceType.Stone => this with { Stone = Stone - amount },
            ResourceType.Gold => this with { Gold = Gold - amount },
            ResourceType.Crystals => this with { Crystals = Crystals - amount },
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown resource type.")
        };
    }

    private static long Validate(long amount, string parameterName)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Resource amounts cannot be negative.");
        }

        return amount;
    }
}
