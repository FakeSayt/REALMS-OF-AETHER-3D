using Realms.Core.World;

namespace Realms.Tests.World;

public sealed class MarchTravelCalculatorTests
{
    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(0, 0, 3, 2, 3)]
    [InlineData(0, 0, -4, 1, 4)]
    [InlineData(2, -3, -1, 2, 5)]
    public void Hex_distance_uses_axial_coordinates(int q1, int r1, int q2, int r2, int expected)
    {
        Assert.Equal(expected, HexGrid.Distance(q1, r1, q2, r2));
    }

    [Fact]
    public void Travel_time_scales_with_distance()
    {
        Assert.Equal(TimeSpan.FromMinutes(3), MarchTravelCalculator.Calculate(3));
    }

    [Fact]
    public void Speed_bonus_reduces_travel_time_but_respects_minimum()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), MarchTravelCalculator.Calculate(3, 50));
        Assert.Equal(TimeSpan.FromSeconds(150), MarchTravelCalculator.Calculate(10, 500));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(1, -1)]
    [InlineData(1, 501)]
    public void Invalid_travel_inputs_are_rejected(int distance, int bonus)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MarchTravelCalculator.Calculate(distance, bonus));
    }
}
