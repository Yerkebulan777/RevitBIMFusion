using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// Исходная пара на 11: восемь коэффициентов, не зависящих от выбранной оси склейки; больше — лучше.
// Качество результата — коэффициенты результата в DimLineScore. На DimLine счёт пары не пишется.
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

    // Overlap: какая часть короткой линии лежит над длинной вдоль (OverlapShare): 1 — целиком, 0 — не перекрываются.
    internal double Overlap { get; init; }

    // Collinearity: поперечная близость осей; продольный зазор только допускает бонус, перекрытие его не уменьшает.
    internal double Collinearity { get; init; }

    // Common: общие опоры двух исходных линий — max(доля общих граней SharedFacesShare, бонус общих элементов SupportUsage.Shared = W / (W + 1)),
    // W = сумма (число живых параллельных линий с общей опорой − 1). Каждая из двух величин — вход, в журнале видны обе (CommonDetails).
    internal double Common { get; init; }

    internal string? CommonDetails { get; init; }

    // WallBetween: стены между исходными линиями перекрывают хотя бы одну вдоль больше WallBetweenMaxMm — −1; стен между нет вообще — +1; иначе 0.
    internal double WallBetween { get; init; }

    // Unique: доля граней готовой линии (ReferenceFaces результата в выбранной позиции оси), которых нет у остальных живых линий без обоих родителей (FaceUsage.UniqueShare): 1 — все, 0,5 — половина, 0 — ни одной.
    // В отличие от остальных коэффициентов пары задаётся для каждой оси отдельно.
    internal double Unique { get; init; }

    public double Total => Proximity + Rooms + Shift + Overlap + Collinearity + Common + WallBetween + Unique;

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
            : 1 - DimLineScore.Ramp(Math.Abs(perpGapMm), CollinearityBestGapMm, CollinearityMaxGapMm);

    // gapMm — |Δperp| пары.
    internal static DimPairScore Of(double gapMm, double rooms, double shift)
        => new(ProximityShare(gapMm), rooms, shift);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm — 0, PenaltyPairGapMm и дальше — штраф −1.
    internal static double ProximityShare(double gapMm)
        => Math.Abs(gapMm) >= PenaltyPairGapMm ? -1 : 1 - DimLineScore.Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    // 0 — у любой линии нет помещения; 1 — общее; 0,5 — разные.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    // Нормали сдвига пары: в одну сторону — 1, встречные — 0.
    internal static double ShiftShare(bool opposes) => !opposes ? 1 : 0;

    // Доля короткой линии, лежащая над длинной вдоль: overlap / shortLength. Перекрытия нет или длина 0 — 0.
    internal static double OverlapShare(double overlap, double shortLength)
        => shortLength <= 0 ? 0 : DimLineScore.Ramp(overlap, 0, shortLength);

    internal string Factors()
        => "Rooms=" + DimLineScore.Format(Rooms)
            + " + Overlap=" + DimLineScore.Format(Overlap)
            + " + Shift=" + DimLineScore.Format(Shift)
            + " + Proximity=" + DimLineScore.Format(Proximity)
            + " + Collinearity=" + DimLineScore.Format(Collinearity)
            + " + Common=" + DimLineScore.Format(Common) + " " + (CommonDetails ?? "faces=0 bonus=0 supports=[] evidence=0")
            + " + WallBetween=" + DimLineScore.Format(WallBetween)
            + " + Unique=" + DimLineScore.Format(Unique);

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
