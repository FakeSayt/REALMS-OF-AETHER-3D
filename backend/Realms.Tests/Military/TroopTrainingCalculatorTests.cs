using Realms.Core.Economy;
using Realms.Core.Military;

namespace Realms.Tests.Military
{
    public sealed class TroopTrainingCalculatorTests
    {
        [Fact]
        public void Calculate_ReturnsScaledCostAndDuration()
        {
            var cost = new ResourceCost(10, 2, 0, 1);

            var quote = TroopTrainingCalculator.Calculate(
                quantity: 100,
                barracksLevel: 10,
                requiredBarracksLevel: 5,
                baseSecondsPerUnit: 12,
                costPerUnit: cost);

            Assert.Equal(100, quote.Quantity);
            Assert.Equal(1_000, quote.Cost.Food);
            Assert.Equal(200, quote.Cost.Wood);
            Assert.True(quote.Duration > TimeSpan.Zero);
        }

        [Fact]
        public void Calculate_RejectsBarracksBelowRequiredLevel()
        {
            Assert.Throws<InvalidOperationException>(() =>
                TroopTrainingCalculator.Calculate(
                    quantity: 10,
                    barracksLevel: 4,
                    requiredBarracksLevel: 5,
                    baseSecondsPerUnit: 10,
                    costPerUnit: new ResourceCost(1, 1, 1, 1)));
        }

        [Fact]
        public void Calculate_RejectsUnreasonableBatchSize()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                TroopTrainingCalculator.Calculate(
                    quantity: 100_001,
                    barracksLevel: 10,
                    requiredBarracksLevel: 1,
                    baseSecondsPerUnit: 10,
                    costPerUnit: new ResourceCost(1, 1, 1, 1)));
        }
    }
}
