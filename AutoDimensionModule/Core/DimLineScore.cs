using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal readonly record struct DimLineScore(
    double Gap,
    double Area,
    double DensityStepMm,
    int CrowdedCount = 0,
    int CollisionCount = 0,
    double Crowding = 0)
{
    private const double MinGapMm = 300;
    private const double BestGapMm = 3000;
    // Independent of CriticalDensityStepMm (crowded count, log only); equal to its default by choice.
    internal const double WorstStepMm = 50;
    internal const double BestStepMm = DimensionReferenceDensity.ShortDimensionMaxMm;
    private const double MinSquareM2 = 1.5;
    private const double MaxSquareM2 = 15;
    internal const double Neutral = 0;
    internal const int WorstCollisions = 10;
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private static readonly double GoldenRatio = (1 + Math.Sqrt(5)) / 2;
    private static readonly double GoldenPosition = 1 / GoldenRatio;
    private static readonly double GoldenPositionDelta = GoldenPosition - 0.5;

    public double StepDensity => ForMerge ? 0 : 2 * NormalizeRange(DensityStepMm, WorstStepMm, BestStepMm) - 1;

    // Stage 12 only: Area, StepDensity and Crowding are neither measured nor counted. The merge rescores its final lines in full.
    internal bool ForMerge { get; init; }

    public bool IsCritical => CrowdedCount > 0;

    public double Collision => 1 - 2 * NormalizeRange(CollisionCount + LineCrossings, 0, WorstCollisions);

    internal int LineCrossings { get; init; }

    internal double? OwnWall { get; init; }

    public double MeanDensity { get; init; }

    public double Total => GateTotal + Collision;

    // Сумма для порога склейки: все коэффициенты, кроме Collision (clash); на 12 Area, StepDensity и Crowding равны 0.
    internal double GateTotal => Gap + (OwnWall ?? 0) + Area + StepDensity + MeanDensity + Proportion + Mass + Crowding;

    internal double Proportion { get; init; }

    // Mass: combined length + weight share; the name keeps the single-coefficient contract while both inputs drive it.
    internal double Mass { get; init; }

    internal double DensityRows { get; init; }



    internal const double OwnWallFullBonus = 1;

    internal static double OwnWallShare(double gapMm)
    {
        double best = DimensionThresholds.PairOwnWallBestGapMm;
        double penalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        return penalty <= best ? gapMm <= best ? OwnWallFullBonus : -1 : 1 - 2 * NormalizeRange(gapMm, best, penalty);
    }

    internal static double GapShare(double wallGapMm) => 2 * NormalizeRange(wallGapMm, MinGapMm, BestGapMm) - 1;

    // Linear by weight priority: Insulation +1 … Invisible −1; unresolved weights behave as Invisible.
    internal static double WeightShare(BoundaryWeight weight) => 1 - 2 * ((int)weight.NormalizeUnknown() - 1) / 4d;

    private static double LengthPart(double lengthMm) => 2 * NormalizeRange(lengthMm, ShortLineMm, LongLineMm) - 1;

    internal static double MassShare(double lengthMm, BoundaryWeight weight) => (LengthPart(lengthMm) + WeightShare(weight)) / 2;

    // Merge upper bound: the merged line re-resolves its weight after the merge, so its weight share is at most +1.
    internal static double MassShareBound(double lengthMm) => (LengthPart(lengthMm) + 1) / 2;

    internal static double MeanDensityShare(int faceCount, double lengthMm)
    {
        if (lengthMm <= 0)
        {
            return 1;
        }

        double facesPerMeter = (double)faceCount / (lengthMm / 1000.0);
        double best = Math.Max(0, DimensionThresholds.MeanDensityBestFacesPerMeter);
        double worst = Math.Max(DimensionThresholds.MeanDensityWorstFacesPerMeter, best + 0.1);
        return 1 - 2 * NormalizeRange(facesPerMeter, best, worst);
    }

    internal static double ProportionShare(double forwardGap, double backwardGap)
    {
        if (forwardGap <= 0 || backwardGap <= 0)
        {
            return 0;
        }

        double position = forwardGap / (forwardGap + backwardGap);
        double share = position <= GoldenPosition
            ? (position - 0.5) / GoldenPositionDelta
            : 1 - (position - GoldenPosition) / GoldenPositionDelta;

        return Math.Max(-1, Math.Min(1, share));
    }

    internal static DimLineScore Calculate(
        int wallGapMm,
        IReadOnlyCollection<double>? roomIsoFtSq,
        DimensionReferenceDensity.Profile density,
        int faceCount = 0,
        double lengthMm = 0,
        bool includeRoomlessPart = false)
        => new(
            GapShare(wallGapMm),
            roomIsoFtSq is { Count: > 0 }
                ? (roomIsoFtSq.Sum(CalculateAreaShare) + (includeRoomlessPart ? 1 : 0)) / (roomIsoFtSq.Count + (includeRoomlessPart ? 1 : 0))
                : 1,
            density.StepMm,
            CrowdedCount: density.CrowdedCount)
        {
            MeanDensity = MeanDensityShare(faceCount, lengthMm),
        };

    internal static DimLineScore CalculateForMerge(int wallGapMm, int faceCount = 0, double lengthMm = 0)
        => new(GapShare(wallGapMm), 0, double.PositiveInfinity)
        {
            ForMerge = true,
            MeanDensity = MeanDensityShare(faceCount, lengthMm),
        };

    private static double CalculateAreaShare(double isoFtSq)
        => 2 * NormalizeRange(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2) - 1;

    internal static double NormalizeRange(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        return Math.Abs(total) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(total);
    }

    public override string ToString()
        => FormatValue(Total) + " (" + FormatFactors() + (ForMerge ? "" : "; densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm))
            + (IsCritical ? " crowded " + CrowdedCount : "") + (LineCrossings > 0 ? " crossLines " + LineCrossings : "") + ")";

    /// <summary>Compact single-line score breakdown without non-scored rows or density step.</summary>
    internal string ToCompactString()
    {
        string factors = ForMerge
            ? "g=" + FormatValue(Gap) + " o=" + FormatValue(OwnWall ?? 0) + " md=" + FormatValue(MeanDensity)
                + " cl=" + FormatValue(Collision) + " p=" + FormatValue(Proportion) + " m=" + FormatValue(Mass)
            : "g=" + FormatValue(Gap) + " o=" + FormatValue(OwnWall ?? 0) + " a=" + FormatValue(Area)
                + " sd=" + FormatValue(StepDensity) + " md=" + FormatValue(MeanDensity) + " cl=" + FormatValue(Collision)
                + " p=" + FormatValue(Proportion) + " m=" + FormatValue(Mass) + " cr=" + FormatValue(Crowding);
        string extras = (IsCritical ? " crowded=" + CrowdedCount : string.Empty)
            + (LineCrossings > 0 ? " cross=" + LineCrossings : string.Empty);
        return FormatValue(Total) + " (" + factors + extras + ")";
    }

    internal string FormatFactors()
        => ForMerge
            ? "gap=" + FormatValue(Gap) + " + own=" + FormatValue(OwnWall ?? 0) + " + meanDens=" + FormatValue(MeanDensity) + " + clash=" + FormatValue(Collision)
                + " + prop=" + FormatValue(Proportion) + " + mass=" + FormatValue(Mass)
            : "gap=" + FormatValue(Gap) + " + own=" + FormatValue(OwnWall ?? 0) + " + area=" + FormatValue(Area)
            + " + stepDens=" + FormatValue(StepDensity) + " + meanDens=" + FormatValue(MeanDensity)
            + " + clash=" + FormatValue(Collision)
            + " + prop=" + FormatValue(Proportion) + " + mass=" + FormatValue(Mass)
            + (Crowding != 0 ? " + crowd=" + FormatValue(Crowding) : "")
            + "; rows=" + FormatValue(DensityRows) + " (not in total)";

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
