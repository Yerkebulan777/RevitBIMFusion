using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal readonly record struct DimPairScore(
    double Proximity,
    double Rooms,
    double Shift)
{
    private const double BestPairGapMm = 150;
    private const double MaxPairGapMm = 1500;
    private const double PenaltyPairGapMm = 3000;
    private const double CollinearityBestGapMm = 50;
    private const double CollinearityMaxGapMm = 500;
    private const double CollinearityAlongGapMm = 300;
    private const double BestCenterMm = 1000;
    private const double MaxCenterMm = 10000;

    internal double Overlap { get; init; }

    internal double Collinearity { get; init; }

    internal double Common { get; init; }

    internal string? CommonDetails { get; init; }

    // Как и Common, считает грани: считается сразу после него.
    internal double Unique { get; init; }

    internal double WallBetween { get; init; }

    // Raw inputs behind each factor, for the refusal log: who gave which score.
    internal string? Inputs { get; init; }

    // Доля дублей граней и сегментов меньшей линии у соседа.
    internal double Duplicates { get; init; }

    internal double Center { get; init; }

    public double Total => Proximity + Rooms + Shift + Overlap + Collinearity + Common + WallBetween + Unique + Duplicates + Center;

    internal static double CommonShare(double facesShare, double supportsShare) => Math.Max(facesShare, supportsShare);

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

    internal static double CollinearityShare(double perpGapMm, double alongGapMm)
        => alongGapMm > CollinearityAlongGapMm
            ? -1
            : 1 - 2 * DimLineScore.NormalizeRange(Math.Abs(perpGapMm), CollinearityBestGapMm, CollinearityMaxGapMm);

    internal static DimPairScore Calculate(double gapMm, double rooms, double shift)
        => new(ProximityShare(gapMm), rooms, shift);

    internal static double ProximityShare(double gapMm)
    {
        double abs = Math.Abs(gapMm);
        return abs <= MaxPairGapMm
            ? 1 - DimLineScore.NormalizeRange(abs, BestPairGapMm, MaxPairGapMm)
            : -DimLineScore.NormalizeRange(abs, MaxPairGapMm, PenaltyPairGapMm);
    }

    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom && !rightHasRoom ? -1
            : !leftHasRoom || !rightHasRoom ? 0
            : sharesRoom ? 1 : 0.5;

    // Доля дублей меньшей линии на шкале -1…1: нет дублей — штраф, все повторены — максимум. Нет граней — нейтрально 0.
    internal static double DuplicatesShare(IReadOnlyList<double> leftMm, IReadOnlyList<double> rightMm)
        => leftMm.Count == 0 || rightMm.Count == 0 ? 0 : (2 * FaceDuplicates.Share(leftMm, rightMm)) - 1;

    internal static double ShiftShare(bool opposes) => !opposes ? 1 : -1;

    internal static double OverlapShare(double overlap, double shortLength)
        => shortLength <= 0 ? -1 : 2 * DimLineScore.NormalizeRange(overlap, 0, shortLength) - 1;

    internal string FormatFactors()
        => "Rooms=" + DimLineScore.FormatValue(Rooms)
            + " + Overlap=" + DimLineScore.FormatValue(Overlap)
            + " + Shift=" + DimLineScore.FormatValue(Shift)
            + " + Proximity=" + DimLineScore.FormatValue(Proximity)
            + " + Collinearity=" + DimLineScore.FormatValue(Collinearity)
            + " + Common=" + DimLineScore.FormatValue(Common) + " " + (CommonDetails ?? "faces=0 bonus=0 supports=[] evidence=0")
            + " + Unique=" + DimLineScore.FormatValue(Unique)
            + " + WallBetween=" + DimLineScore.FormatValue(WallBetween)
            + " + Duplicates=" + DimLineScore.FormatValue(Duplicates)
            + " + Center=" + DimLineScore.FormatValue(Center);

    public override string ToString() => DimLineScore.FormatValue(Total) + " (" + FormatFactors() + ")";
}
