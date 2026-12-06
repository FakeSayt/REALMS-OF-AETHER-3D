namespace Realms.Core.Economy;

public sealed record ProductionResult(
    long Food,
    long Wood,
    long Stone,
    long Gold,
    decimal FoodRemainder,
    decimal WoodRemainder,
    decimal StoneRemainder,
    decimal GoldRemainder);

/// <summary>Calculates whole resources while retaining fractional production between claims.</summary>
public static class ProductionCalculator
{
    public static ProductionResult Calculate(
        TimeSpan elapsed,
        TimeSpan offlineCap,
        decimal foodPerHour,
        decimal woodPerHour,
        decimal stonePerHour,
        decimal goldPerHour,
        decimal foodRemainder = 0,
        decimal woodRemainder = 0,
        decimal stoneRemainder = 0,
        decimal goldRemainder = 0)
    {
        if (elapsed < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (offlineCap <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(offlineCap));

        ValidateRate(foodPerHour, nameof(foodPerHour));
        ValidateRate(woodPerHour, nameof(woodPerHour));
        ValidateRate(stonePerHour, nameof(stonePerHour));
        ValidateRate(goldPerHour, nameof(goldPerHour));
        ValidateRemainder(foodRemainder, nameof(foodRemainder));
        ValidateRemainder(woodRemainder, nameof(woodRemainder));
        ValidateRemainder(stoneRemainder, nameof(stoneRemainder));
        ValidateRemainder(goldRemainder, nameof(goldRemainder));

        var effectiveHours = (decimal)Math.Min(elapsed.Ticks, offlineCap.Ticks) / TimeSpan.TicksPerHour;
        var food = Accrue(foodPerHour, effectiveHours, foodRemainder);
        var wood = Accrue(woodPerHour, effectiveHours, woodRemainder);
        var stone = Accrue(stonePerHour, effectiveHours, stoneRemainder);
        var gold = Accrue(goldPerHour, effectiveHours, goldRemainder);

        return new ProductionResult(
            food.Amount, wood.Amount, stone.Amount, gold.Amount,
            food.Remainder, wood.Remainder, stone.Remainder, gold.Remainder);
    }

    private static (long Amount, decimal Remainder) Accrue(
        decimal rate, decimal hours, decimal remainder)
    {
        var total = checked(rate * hours + remainder);
        var whole = decimal.Floor(total);
        return (checked((long)whole), total - whole);
    }

    private static void ValidateRate(decimal value, string name)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(name, "Production rates cannot be negative.");
    }

    private static void ValidateRemainder(decimal value, string name)
    {
        if (value < 0 || value >= 1)
            throw new ArgumentOutOfRangeException(name, "Production remainder must be in [0, 1).");
    }
}
