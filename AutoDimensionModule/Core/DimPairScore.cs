using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal readonly record struct DimPairScore(
    double Rooms,
    double Shift)
{
    private const double CollinearityBestPerpGapMm = 150;
    private const double CollinearityMaxPerpGapMm = 1500;
    private const double BestEndGapMm = 300;
    private const double BestCenterMm = 1000;
    private const double MaxCenterMm = 10000;

    internal double Overlap { get; init; }

    internal double Collinearity { get; init; }

    internal double Common { get; init; }

    internal string? CommonDetails { get; init; }

    // Ближайшие концы линий: +1 при ≤ 300 мм, −1 при зазоре, равном порогу склейки (CollinearGapMm, 1000 мм), линейно между ними.
    internal double EndGap { get; init; }

    internal double WallBetween { get; init; }

    // Raw inputs behind each factor, for the refusal log: who gave which score.
    internal string? Inputs { get; init; }

    // Доля дублей граней и сегментов меньшей линии у соседа.
    internal double Duplicates { get; init; }

    internal double Center { get; init; }

    public double Total => Rooms + Shift + Overlap + Collinearity + Common + WallBetween + EndGap + Duplicates + Center;

    internal static double EndGapShare(double endGapMm)
        => 1 - 2 * DimLineScore.NormalizeRange(endGapMm, BestEndGapMm, Math.Max(DimensionThresholds.CollinearGapMm, BestEndGapMm + 1));

    internal static double CommonShare(double facesShare, double supportsShare, double geoTouchShare)
        => Math.Max(Math.Max(facesShare, supportsShare), geoTouchShare);

    internal static double CenterShare(double distanceMm)
        => 1 - 2 * DimLineScore.NormalizeRange(distanceMm, BestCenterMm, MaxCenterMm);

    internal static double SharedFacesShare(IReadOnlyList<FaceKey> left, IReadOnlyList<FaceKey> right)
    {
        int fewer = Math.Min(left.Count, right.Count);
        if (fewer == 0)
        {
            return 0;
        }

        int shared = 0;
        foreach (FaceKey face in left)
        {
            if (right.Contains(face))
            {
                shared++;
            }
        }

        return 2 * ((double)shared / fewer) - 1;
    }

    // Парабола: 1 при BestPerpGap (там почти плоско), -1 при MaxPerpGap (там спад круче всего), между ними t², а не линейно.
    internal static double CollinearityShare(double perpGapMm)
    {
        double t = DimLineScore.NormalizeRange(Math.Abs(perpGapMm), CollinearityBestPerpGapMm, CollinearityMaxPerpGapMm);
        return 1 - 2 * t * t;
    }

    internal static DimPairScore Calculate(double rooms, double shift)
        => new(rooms, shift);

    // Разные помещения у обеих линий: +1 при расстоянии между центрами ≤ 1 м, −1 при ≥ 10 м, линейно между ними.
    // Расстояние неизвестно (null) — прежние 0,5.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom, double? roomCenterDistanceMm = null)
        => !leftHasRoom && !rightHasRoom ? -1
            : !leftHasRoom || !rightHasRoom ? 0
            : sharesRoom ? 1
            : roomCenterDistanceMm is double distance ? 1 - 2 * DimLineScore.NormalizeRange(distance, BestCenterMm, MaxCenterMm)
            : 0.5;

    // Доля дублей меньшей линии на шкале -1…1: нет дублей — штраф, все повторены — максимум. Нет граней — нейтрально 0.
    internal static double DuplicatesShare(IReadOnlyList<FaceDuplicates.Placed> left, IReadOnlyList<FaceDuplicates.Placed> right)
        => left.Count == 0 || right.Count == 0 ? 0 : (2 * FaceDuplicates.Share(left, right)) - 1;

    internal static double ShiftShare(BoundaryWeight leftWeight, BoundaryWeight rightWeight, bool opposes)
        => leftWeight != rightWeight ? 0 : opposes ? -1 : 1;

    internal static double OverlapShare(double overlap, double shortLength)
        => shortLength <= 0 ? -1 : 2 * DimLineScore.NormalizeRange(overlap, 0, shortLength) - 1;

    internal string FormatFactors()
        => "Rooms=" + DimLineScore.FormatValue(Rooms)
            + " + Overlap=" + DimLineScore.FormatValue(Overlap)
            + " + Shift=" + DimLineScore.FormatValue(Shift)
            + " + Collinearity=" + DimLineScore.FormatValue(Collinearity)
            + " + Common=" + DimLineScore.FormatValue(Common) + " " + (CommonDetails ?? "faces=0 bonus=0 supports=[] evidence=0")
            + " + EndGap=" + DimLineScore.FormatValue(EndGap)
            + " + WallBetween=" + DimLineScore.FormatValue(WallBetween)
            + " + Duplicates=" + DimLineScore.FormatValue(Duplicates)
            + " + Center=" + DimLineScore.FormatValue(Center);

    public override string ToString() => DimLineScore.FormatValue(Total) + " (" + FormatFactors() + ")";
}
