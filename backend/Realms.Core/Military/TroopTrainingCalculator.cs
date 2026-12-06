using Realms.Core.Economy;

namespace Realms.Core.Military
{
    public sealed record TroopTrainingQuote(
        int Quantity,
        ResourceCost Cost,
        TimeSpan Duration);

    public static class TroopTrainingCalculator
    {
        public static TroopTrainingQuote Calculate(
            int quantity,
            int barracksLevel,
            int requiredBarracksLevel,
            int baseSecondsPerUnit,
            ResourceCost costPerUnit,
            decimal technologySpeedBonus = 0m,
            decimal speedBonusPerBarracksLevel = 0.01m)
        {
            ArgumentNullException.ThrowIfNull(costPerUnit);

            if (quantity is < 1 or > 100_000)
            {
                throw new ArgumentOutOfRangeException(nameof(quantity));
            }

            if (barracksLevel is < 1 or > 50)
            {
                throw new ArgumentOutOfRangeException(nameof(barracksLevel));
            }

            if (requiredBarracksLevel is < 1 or > 50 || barracksLevel < requiredBarracksLevel)
            {
                throw new InvalidOperationException("Barracks level is too low for this troop tier.");
            }

            if (baseSecondsPerUnit <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(baseSecondsPerUnit));
            }

            if (technologySpeedBonus is < 0m or > 2m)
            {
                throw new ArgumentOutOfRangeException(nameof(technologySpeedBonus));
            }

            if (speedBonusPerBarracksLevel is < 0m or > 0.1m)
            {
                throw new ArgumentOutOfRangeException(nameof(speedBonusPerBarracksLevel));
            }

            var speedMultiplier = 1m
                + (barracksLevel * speedBonusPerBarracksLevel)
                + technologySpeedBonus;

            var totalSeconds = decimal.Ceiling(
                (baseSecondsPerUnit * (decimal)quantity) / speedMultiplier);

            if (totalSeconds <= 0m || totalSeconds > (decimal)TimeSpan.MaxValue.TotalSeconds)
            {
                throw new InvalidOperationException("Calculated training duration is outside the supported range.");
            }

            return new TroopTrainingQuote(
                quantity,
                costPerUnit.Scale(quantity),
                TimeSpan.FromSeconds((double)totalSeconds));
        }
    }
}
