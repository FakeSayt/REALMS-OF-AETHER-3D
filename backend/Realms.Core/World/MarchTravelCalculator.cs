namespace Realms.Core.World;

public static class HexGrid
{
    /// <summary>Axial-coordinate distance for a pointy-top hex grid.</summary>
    public static int Distance(int fromQ, int fromR, int toQ, int toR)
    {
        var dq = (long)toQ - fromQ;
        var dr = (long)toR - fromR;
        var distance = Math.Max(Math.Abs(dq), Math.Max(Math.Abs(dr), Math.Abs(dq + dr)));
        return checked((int)distance);
    }
}

public static class MarchTravelCalculator
{
    public const int BaseSecondsPerHex = 60;
    public const int MinimumSecondsPerHex = 15;

    public static TimeSpan Calculate(int distanceHexes, int speedBonusPercent = 0)
    {
        if (distanceHexes <= 0)
            throw new ArgumentOutOfRangeException(nameof(distanceHexes));
        if (speedBonusPercent is < 0 or > 500)
            throw new ArgumentOutOfRangeException(nameof(speedBonusPercent));

        var secondsPerHex = Math.Max(MinimumSecondsPerHex,
            BaseSecondsPerHex / (1d + speedBonusPercent / 100d));
        var totalSeconds = Math.Ceiling(distanceHexes * secondsPerHex);
        return TimeSpan.FromSeconds(totalSeconds);
    }
}
