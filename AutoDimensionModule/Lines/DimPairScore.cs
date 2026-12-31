using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;


namespace AutoDimensionModule.Lines;

internal readonly record struct DimPairScore(
    double Rooms,
    double Shift)
{
    private const double CollinearityBestPerpGapMm = 10;
    private const double CollinearityMaxPerpGapMm = 1000;
    private const double BestEndGapMm = 300;
    private const double BestCenterMm = 500;
    private const double MaxCenterMm = 5000;
    private const double BestRoomCenterMm = 1000;
    private const double MaxRoomCenterMm = 10000;

    internal double Overlap { get; init; }

    internal double Collinearity { get; init; }

    internal double Common { get; init; }

    internal string? CommonDetails { get; init; }

    // Ближайшие концы линий: +1 при ≤ 300 мм, −1 при зазоре, равном CollinearGapMm, линейно между ними.
    internal double EndGap { get; init; }

    internal double WallBetween { get; init; }

    // Raw inputs behind each factor, for the refusal log: who gave which score.
    internal string? Inputs { get; init; }

    // Доля дублей граней и сегментов меньшей линии у соседа.
    internal double Duplicates { get; init; }

    internal double Center { get; init; }

    public double Total => (Rooms + Shift + Overlap + Collinearity + Common + WallBetween + EndGap + Duplicates + Center) / 9.0;

    internal static double EndGapShare(double endGapMm)
        => 1 - 2 * DimLineScore.NormalizeRange(endGapMm, BestEndGapMm, Math.Max(DimensionThresholds.CollinearGapMm, BestEndGapMm + 1));

    internal static double CommonShare(double facesShare, double supportsShare, double geoTouchShare)
        => Math.Max(Math.Max(facesShare, supportsShare), geoTouchShare);

    internal static double CenterShare(double distanceMm)
        => 1 - 2 * DimLineScore.NormalizeRange(distanceMm, BestCenterMm, MaxCenterMm);

    internal static double SharedFacesShare(IReadOnlyList<FaceKey> left, IReadOnlyList<FaceKey> right)
    {
        int fewer = Math.Min(left.Count, right.Count);
        return fewer == 0 ? 0 : 2 * ((double)left.Count(right.Contains) / fewer) - 1;
    }

    // Линейно: +1 при ≤ BestPerpGap, −1 при ≥ MaxPerpGap.
    internal static double CollinearityShare(double perpGapMm)
        => 1 - 2 * DimLineScore.NormalizeRange(Math.Abs(perpGapMm), CollinearityBestPerpGapMm, CollinearityMaxPerpGapMm);

    // Центры помещений или середина линии без помещения: +1 при ≤ 1 м, −1 при ≥ 10 м.
    // Расстояние неизвестно (null) — прежние 0,5.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom, double? roomCenterDistanceMm = null)
        => !leftHasRoom && !rightHasRoom ? -1
            : sharesRoom ? 1
            : roomCenterDistanceMm is double distance ? 1 - 2 * DimLineScore.NormalizeRange(distance, BestRoomCenterMm, MaxRoomCenterMm)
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
