using System.Globalization;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal readonly record struct DimLineScore(
    double Gap,
    double Area,
    double Center,
    double DensityStepMm,
    int CrowdedCount = 0,
    int CollisionCount = 0)
{
    internal const int MaxFaceGapMm = 5000;
    private const double MinGapMm = 500;
    private const double BestGapMm = 3000;
    private const double BestCenterMm = 1000;
    private const double MaxCenterMm = 10000;
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    internal const double Neutral = 0.5;
    internal const int WorstCollisions = 10;
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private static readonly double GoldenRatioLn = Math.Log((1 + Math.Sqrt(5)) / 2);

    public double Density => IsCritical ? 0 : 1;

    public bool IsCritical => CrowdedCount > 0;

    public double Collision => 1 - Ramp(CollisionCount, 1, WorstCollisions);

    internal double? OwnWall { get; init; }

    public double Total => Gap + (OwnWall ?? 0) + Area + Center + Density + Collision + TextMargin + Proportion + Length;

    internal double Proportion { get; init; }

    internal double Length { get; init; }

    internal double DensityRows { get; init; }

    internal double TextMargin { get; init; }

    internal static double OwnWallShare(double gapMm)
    {
        double best = DimensionThresholds.PairOwnWallBestGapMm;
        double penalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        return penalty <= best ? gapMm <= best ? 1 : -1 : 1 - 2 * Ramp(gapMm, best, penalty);
    }

    internal static double LengthShare(double lengthMm) => Ramp(lengthMm, ShortLineMm, LongLineMm);

    internal static double ProportionShare(double forwardGap, double backwardGap)
    {
        if (forwardGap <= 0 || backwardGap <= 0)
        {
            return 0;
        }

        double ratioLn = Math.Log(Math.Max(forwardGap, backwardGap) / Math.Min(forwardGap, backwardGap));
        return 1 - Math.Min(1, Math.Abs(ratioLn - GoldenRatioLn) / (2 * GoldenRatioLn));
    }

    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MaxFaceGapMm : wallGapMm;

    internal static DimLineScore Of(
        int wallGapMm,
        double? isoFtSq,
        double centerShare,
        DimensionReferenceDensity.Profile density)
        => new(
            Ramp(wallGapMm, MinGapMm, BestGapMm),
            isoFtSq is double iso ? AreaShare(iso) : Neutral,
            centerShare,
            density.StepMm,
            CrowdedCount: density.CrowdedCount);

    internal static double CenterShare(double centerMm) => 1 - Ramp(centerMm, BestCenterMm, MaxCenterMm);

    private static double AreaShare(double isoFtSq)
        => 1 - Ramp(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2);

    internal static double Ramp(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        return Math.Abs(total) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(total);
    }

    public override string ToString()
        => Format(Total) + " (" + Factors() + "; densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + ")";

    internal string Factors()
        => "g=" + Format(Gap) + " + o=" + Format(OwnWall ?? 0) + " + a=" + Format(Area)
            + " + c=" + Format(Center) + " + d=" + Format(Density)
            + " + k=" + Format(Collision)
            + " + Proportion=" + Format(Proportion) + " + Length=" + Format(Length) + " + TextMargin=" + Format(TextMargin)
            + "; DensityRows=" + Format(DensityRows) + " (вне суммы)";

    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right, double leftLengthMm, double rightLengthMm)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        string tie = sign == 0 ? " tie Δ" + Format(Math.Abs(left.Total - right.Total)) : "";
        return "#" + leftId + verdict + "#" + rightId + " " + pass + tie + " " + left + " / " + right
            + " len " + Format(leftLengthMm) + "/" + Format(rightLengthMm);
    }

    internal static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
