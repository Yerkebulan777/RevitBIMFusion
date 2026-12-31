using System.Globalization;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Lines;

internal readonly record struct DimLineScore(
    double Gap,
    double Area,
    double DensityStepMm,
    int CrowdedCount = 0,
    int CollisionCount = 0,
    double Crowding = 0)
{
    private const double MinGapMm = 300;
    internal const double BestGapMm = 3000;
    internal const double WorstStepMm = 25;
    internal const double BestStepMm = 175;
    private const double MinSquareM2 = 1.5;
    private const double MaxSquareM2 = 15;
    internal const int WorstCollisions = 5;
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private static readonly double GoldenRatio = (1 + Math.Sqrt(5)) / 2;
    private static readonly double GoldenPosition = 1 / GoldenRatio;
    private static readonly double GoldenPositionDelta = GoldenPosition - 0.5;

    // An infinite step can also mean all placed segments are long.
    internal bool NoSegments { get; init; }

    public double StepDensity => NoSegments ? 0 : 2 * NormalizeRange(DensityStepMm, WorstStepMm, BestStepMm) - 1;

    public bool IsCritical => CrowdedCount > 0;

    public double Collision
    {
        get
        {
            double hits = (double)CollisionCount + LineCrossings;
            // At saturation keep at least one hit uncompensated. The maximum credit then falls as 1 / hits.
            double creditLimit = hits < WorstCollisions ? WorstCollisions : WorstCollisions * (WorstCollisions - 1) / hits;
            return NormalizeRange(Math.Min(CrossingWalls, creditLimit), 0, WorstCollisions)
                - NormalizeRange(hits, 0, WorstCollisions);
        }
    }

    internal int LineCrossings { get; init; }

    // Walls perpendicular to the line whose footprint the Outline crosses.
    internal int CrossingWalls { get; init; }

    // Height H of the line's Outline (line length x H toward ShiftNormal): the one frame Collision counts walls, columns, texts and other lines' outlines against.
    internal double OutlineHeightFt { get; init; }

    internal double? OwnWall { get; init; }

    public double MeanDensity { get; init; }

    // Три равновесных показателя на шкале [-1, +1]; Ceiling — общий максимум Total.
    internal const double Ceiling = 1;

    public double Placement => ((OwnWall ?? 0) + Collision + Crowding) / 3.0;

    public double Context => (Area + Proportion + Mass) / 3.0;

    public double Density => (Gap + MeanDensity + StepDensity) / 3.0;

    public double Total => (Placement + Context + Density) / 3.0;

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

    // Optimistic line bound for the merge queue: coefficients the queue has not measured yet stay at +1
    // (Collision is +1 too: perpendicular walls alone can reach it, so the bound's Total is Ceiling and never below a measured line).
    internal static DimLineScore MergeUpperBound(double gap, double? ownWall, double proportion, double mass)
        => new(gap, 1, BestStepMm)
        {
            CrossingWalls = WorstCollisions,
            OwnWall = ownWall,
            MeanDensity = 1,
            Proportion = proportion,
            Crowding = 1,
            Mass = mass,
        };

    // MeanDensity from Profile.MeanSegmentMm: −1 at ≤ MeanSegmentWorstMm, +1 at ≥ MeanSegmentBestMm, neutral without placed segments.
    internal static double MeanSegmentShare(double meanMm)
    {
        if (double.IsPositiveInfinity(meanMm))
        {
            return 0;
        }

        double worst = DimensionThresholds.MeanSegmentWorstMm;
        double best = Math.Max(DimensionThresholds.MeanSegmentBestMm, worst + 1);
        return 2 * NormalizeRange(meanMm, worst, best) - 1;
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

    internal static DimLineScore Calculate(int wallGapMm, IReadOnlyCollection<double>? roomIsoFtSq, DimensionReferenceDensity.Profile density, bool includeRoomlessPart = false)
        => new DimLineScore(
            GapShare(wallGapMm),
            roomIsoFtSq is { Count: > 0 }
                ? (roomIsoFtSq.Sum(CalculateAreaShare) + (includeRoomlessPart ? 1 : 0)) / (roomIsoFtSq.Count + (includeRoomlessPart ? 1 : 0))
                : 1,
            density.StepMm).WithDensity(density);

    internal DimLineScore WithDensity(DimensionReferenceDensity.Profile density) => this with
    {
        DensityStepMm = density.StepMm,
        CrowdedCount = density.CrowdedCount,
        NoSegments = double.IsPositiveInfinity(density.MeanSegmentMm) && double.IsPositiveInfinity(density.StepMm),
        MeanDensity = MeanSegmentShare(density.MeanSegmentMm),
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
        => FormatValue(Total) + " (" + FormatFactors() + "; densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + (LineCrossings > 0 ? " crossLines " + LineCrossings : "") + ")";

    /// <summary>Compact single-line score breakdown without non-scored rows or density step.</summary>
    internal string ToCompactString() => FormatValue(Total) + " (" + FormatCompactFactors() + ")";

    internal string FormatCompactFactors()
    {
        string factors = "pl=" + FormatValue(Placement)
            + "[o=" + FormatValue(OwnWall ?? 0) + " cl=" + FormatValue(Collision) + " cr=" + FormatValue(Crowding) + "]"
            + " ctx=" + FormatValue(Context)
            + "[a=" + FormatValue(Area) + " p=" + FormatValue(Proportion) + " m=" + FormatValue(Mass) + "]"
            + " dn=" + FormatValue(Density)
            + "[g=" + FormatValue(Gap) + " md=" + FormatValue(MeanDensity) + " sd=" + FormatValue(StepDensity) + "]";
        string extras = (IsCritical ? " crowded=" + CrowdedCount : string.Empty)
            + (LineCrossings > 0 ? " cross=" + LineCrossings : string.Empty)
            + (CollisionCount > 0 ? " hits=" + CollisionCount : string.Empty)
            + (CrossingWalls > 0 ? " walls=" + CrossingWalls : string.Empty);
        return factors + extras;
    }

    internal string FormatFactors()
        => "pl=" + FormatValue(Placement)
        + " (own=" + FormatValue(OwnWall ?? 0) + " clash=" + FormatValue(Collision)
        + (Crowding != 0 ? " crowd=" + FormatValue(Crowding) : "") + ")"
        + " + ctx=" + FormatValue(Context)
        + " (area=" + FormatValue(Area) + " prop=" + FormatValue(Proportion) + " mass=" + FormatValue(Mass) + ")"
        + " + dn=" + FormatValue(Density)
        + " (gap=" + FormatValue(Gap) + " meanDens=" + FormatValue(MeanDensity) + " stepDens=" + FormatValue(StepDensity) + ")"
        + "; rows=" + FormatValue(DensityRows) + " (not in total)";

    internal static string FormatValue(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
