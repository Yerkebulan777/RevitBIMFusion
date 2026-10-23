using System.Globalization;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal readonly record struct DimLineScore(
    double Gap,
    double Area,
    double Center,
    double DensityStepMm,
    int CrowdedCount = 0,
    int CollisionCount = 0,
    double Crowding = 0)
{
    internal const int MaxFaceGapMm = 5000;
    private const double MinGapMm = 500;
    private const double BestGapMm = 3000;
    private const double BestCenterMm = 1000;
    private const double MaxCenterMm = 10000;
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    internal const double Neutral = 0.5;
    internal const int WorstCollisions = 9;
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private static readonly double GoldenRatioLn = Math.Log((1 + Math.Sqrt(5)) / 2);

    public double Density => IsCritical ? -1 : DensityStepMm < 2 * DimensionThresholds.CriticalDensityStepMm ? 0 : 1;

    public bool IsCritical => CrowdedCount > 0;

    public double Collision => 1 - 2 * NormalizeRange(CollisionCount + LineCrossings, 1, WorstCollisions);

    internal int LineCrossings { get; init; }

    internal double? OwnWall { get; init; }

    public double Total => Gap + (OwnWall ?? 0) + Area + Center + Density + Collision + TextMargin + Proportion + Length - Crowding;

    internal double Proportion { get; init; }

    internal double Length { get; init; }

    internal double DensityRows { get; init; }

    internal double TextMargin { get; init; }

    internal static double OwnWallShare(double gapMm)
    {
        double best = DimensionThresholds.PairOwnWallBestGapMm;
        double penalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        return penalty <= best ? gapMm <= best ? 1 : -1 : 1 - 2 * NormalizeRange(gapMm, best, penalty);
    }

    internal static double LengthShare(double lengthMm) => NormalizeRange(lengthMm, ShortLineMm, LongLineMm);

    internal static double ProportionShare(double forwardGap, double backwardGap)
    {
        if (forwardGap <= 0 || backwardGap <= 0)
        {
            return 0;
        }

        double ratioLn = Math.Log(Math.Max(forwardGap, backwardGap) / Math.Min(forwardGap, backwardGap));
        return 1 - Math.Min(1, Math.Abs(ratioLn - GoldenRatioLn) / (2 * GoldenRatioLn));
    }

    internal static int ClampWallGapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MaxFaceGapMm : wallGapMm;

    internal static DimLineScore Calculate(
        int wallGapMm,
        double? isoFtSq,
        double centerShare,
        DimensionReferenceDensity.Profile density)
        => new(
            NormalizeRange(wallGapMm, MinGapMm, BestGapMm),
            isoFtSq is double iso ? CalculateAreaShare(iso) : Neutral,
            centerShare,
            density.StepMm,
            CrowdedCount: density.CrowdedCount);

    internal static double CalculateCenterShare(double centerMm) => 1 - NormalizeRange(centerMm, BestCenterMm, MaxCenterMm);

    private static double CalculateAreaShare(double isoFtSq)
        => 1 - NormalizeRange(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2);

    internal static double NormalizeRange(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        return Math.Abs(total) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(total);
    }

    public override string ToString()
        => FormatValue(Total) + " (" + FormatFactors() + "; densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + (LineCrossings > 0 ? " crossLines " + LineCrossings : "") + ")";

    internal string FormatFactors()
        => "g=" + FormatValue(Gap) + " + o=" + FormatValue(OwnWall ?? 0) + " + a=" + FormatValue(Area)
            + " + c=" + FormatValue(Center) + " + d=" + FormatValue(Density)
            + " + k=" + FormatValue(Collision)
            + " + Proportion=" + FormatValue(Proportion) + " + Length=" + FormatValue(Length) + " + TextMargin=" + FormatValue(TextMargin)
            + (Crowding > 0 ? " - crowd=" + FormatValue(Crowding) : "")
            + "; DensityRows=" + FormatValue(DensityRows) + " (not in total)";

    internal static string FormatComparison(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right, double leftLengthMm, double rightLengthMm)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        string tie = sign == 0 ? " tie Δ" + FormatValue(Math.Abs(left.Total - right.Total)) : "";
        return "#" + leftId + verdict + "#" + rightId + " " + pass + tie + " " + left + " / " + right
            + " len " + FormatValue(leftLengthMm) + "/" + FormatValue(rightLengthMm);
    }

    internal static string FormatValue(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
