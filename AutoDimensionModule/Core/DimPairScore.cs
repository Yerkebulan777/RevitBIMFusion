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

    internal double Overlap { get; init; }

    internal double Collinearity { get; init; }

    internal double Common { get; init; }

    internal string? CommonDetails { get; init; }

    internal double WallBetween { get; init; }

    internal double Unique { get; init; }

    // Доля дублей граней и сегментов меньшей линии у соседа: склейка их убирает, такие пары идут первыми.
    internal double Duplicates { get; init; }

    public double Total => GateTotal + Duplicates;

    // Минимумы склейки сравниваются без Duplicates: дубль только упорядочивает пары и не склеивает линии через стену.
    internal double GateTotal => Proximity + Rooms + Shift + Overlap + Collinearity + Common + WallBetween + Unique;

    internal static double CommonShare(double facesShare, double supportsShare) => Math.Max(facesShare, supportsShare);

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

        return (double)shared / fewer;
    }

    internal static double CollinearityShare(double perpGapMm, double alongGapMm)
        => alongGapMm > CollinearityAlongGapMm
            ? 0
            : 1 - DimLineScore.NormalizeRange(Math.Abs(perpGapMm), CollinearityBestGapMm, CollinearityMaxGapMm);

    internal static DimPairScore Calculate(double gapMm, double rooms, double shift)
        => new(ProximityShare(gapMm), rooms, shift);

    internal static double ProximityShare(double gapMm)
        => Math.Abs(gapMm) >= PenaltyPairGapMm ? -1 : 1 - DimLineScore.NormalizeRange(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    internal static double ShiftShare(bool opposes) => !opposes ? 1 : 0;

    internal static double OverlapShare(double overlap, double shortLength)
        => shortLength <= 0 ? 0 : DimLineScore.NormalizeRange(overlap, 0, shortLength);

    internal string FormatFactors()
        => "Rooms=" + DimLineScore.FormatValue(Rooms)
            + " + Overlap=" + DimLineScore.FormatValue(Overlap)
            + " + Shift=" + DimLineScore.FormatValue(Shift)
            + " + Proximity=" + DimLineScore.FormatValue(Proximity)
            + " + Collinearity=" + DimLineScore.FormatValue(Collinearity)
            + " + Common=" + DimLineScore.FormatValue(Common) + " " + (CommonDetails ?? "faces=0 bonus=0 supports=[] evidence=0")
            + " + WallBetween=" + DimLineScore.FormatValue(WallBetween)
            + " + Unique=" + DimLineScore.FormatValue(Unique)
            + " + Duplicates=" + DimLineScore.FormatValue(Duplicates);

    public override string ToString() => DimLineScore.FormatValue(Total) + " (" + FormatFactors() + ")";
}
