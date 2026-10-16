using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// Счёт пары двух линий: сумма коэффициентов (Rooms Proportion Unique Overlap Shift Length Proximity OwnWall TextMargin Collinearity SharedFaces WallBetween); WallBetween ∈ {-1; 0; 1}, больше — лучше.
// DensityRows (ряды текста) — только в логе.
// Только склейка 10: пара двух линий. На DimLine не пишется.
// Охват добавляется после минимумов: счёт пары до 13, склейки — до 18.
internal readonly record struct DimPairScore(
    double Proximity,
    double Rooms,
    double Shift)
{
    private const double BestPairGapMm = 150;
    private const double MaxPairGapMm = 1500;
    private const double PenaltyPairGapMm = 3000;
    private const double CollinearityMaxGapMm = 300;
    // Длина линии склейки: 1000 мм и короче — 0, 10000 мм и длиннее — 1.
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    // Логарифмы отношений (большая сторона к меньшей): квадрат, A-формат, золотое сечение, двойной квадрат.
    private static readonly double[] ProportionsLn = [0, Math.Log(Math.Sqrt(2)), Math.Log((1 + Math.Sqrt(5)) / 2), Math.Log(2)];
    // Допуск пропорции в натуральном логарифме отношения (≈ ±16 %): дальше от каждой — 0.
    private const double ProportionToleranceLn = 0.15;

    // Proportion: пропорция линии склейки к поперечному просвету между стенами (ProportionShare).
    internal double Proportion { get; init; }

    // Unique: 1 — все грани свои, −1 — все уже есть у других, между ними линейно (FaceUsage.UniqueShare).
    internal double Unique { get; init; }

    // Overlap: какая часть короткой линии лежит над длинной вдоль (OverlapShare): 1 — целиком, 0 — не перекрываются.
    internal double Overlap { get; init; }

    // Length: длина линии склейки (LengthShare).
    internal double Length { get; init; }

    // DensityRows: ряды подписей готовой цепочки (PairTextPacking). В счёт не входит — только лог и TextMargin при ухудшении запаса.
    internal double DensityRows { get; init; }

    // TextMargin: запас перед текстом готовой цепочки против худшего родителя (PairTextPacking.MarginShare).
    internal double TextMargin { get; init; }

    internal double OwnWall { get; init; }

    // Collinearity: поперечная близость осей; продольный зазор только допускает бонус, перекрытие его не уменьшает.
    internal double Collinearity { get; init; }

    internal double SharedFaces { get; init; }

    // WallBetween: стены между исходными линиями перекрывают хотя бы одну вдоль больше WallBetweenMaxMm — −1; стен между нет вообще — +1; иначе 0.
    internal double WallBetween { get; init; }

    internal double ReachShare { get; init; }

    public double Total => Proximity + Rooms + Shift + TextMargin + Proportion + Unique + Overlap + Length + OwnWall + Collinearity + SharedFaces + WallBetween + ReachShare;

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
        => alongGapMm > CollinearityMaxGapMm
            ? 0
            : 1 - DimLineScore.Ramp(Math.Abs(perpGapMm), 0, CollinearityMaxGapMm);

    // gapMm — |Δperp| пары.
    internal static DimPairScore Of(double gapMm, double rooms, double shift)
        => new(ProximityShare(gapMm), rooms, shift);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm — 0, PenaltyPairGapMm и дальше — штраф −1.
    internal static double ProximityShare(double gapMm)
        => Math.Abs(gapMm) >= PenaltyPairGapMm ? -1 : 1 - DimLineScore.Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    internal static double OwnWallShare(double gapMm)
    {
        double best = DimensionThresholds.PairOwnWallBestGapMm;
        double penalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        return penalty <= best ? gapMm <= best ? 1 : -1 : 1 - 2 * DimLineScore.Ramp(gapMm, best, penalty);
    }

    // 0 — у любой линии нет помещения; 1 — общее; 0,5 — разные.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    // Нормали сдвига пары: в одну сторону — 1, встречные — 0.
    internal static double ShiftShare(bool opposes) => !opposes ? 1 : 0;

    // Доля короткой линии, лежащая над длинной вдоль: overlap / shortLength. Перекрытия нет или длина 0 — 0.
    internal static double OverlapShare(double overlap, double shortLength)
        => shortLength <= 0 ? 0 : DimLineScore.Ramp(overlap, 0, shortLength);

    // Длина линии склейки: длиннее — лучше. ShortLineMm и короче — 0, LongLineMm и длиннее — 1.
    internal static double LengthShare(double lengthMm) => DimLineScore.Ramp(lengthMm, ShortLineMm, LongLineMm);

    // Длина линии к поперечному просвету: большая сторона к меньшей, ближайший из ProportionsLn — 1, дальше ProportionToleranceLn — 0.
    // spanMm — просвет между стенами (DimLine.TransverseSpanMm); 0 — просвета нет: хвалить нечего.
    internal static double ProportionShare(double lengthMm, double spanMm)
    {
        if (lengthMm <= 0 || spanMm <= 0)
        {
            return 0;
        }

        double ratioLn = Math.Log(Math.Max(lengthMm, spanMm) / Math.Min(lengthMm, spanMm));
        double nearest = double.MaxValue;
        foreach (double proportionLn in ProportionsLn)
        {
            nearest = Math.Min(nearest, Math.Abs(ratioLn - proportionLn));
        }

        return 1 - Math.Min(1, nearest / ProportionToleranceLn);
    }

    // Счёт склейки ниже minScore — отказ: те же буквы, сначала линия, затем пара.
    internal string Factors()
        => "Rooms" + DimLineScore.Format(Rooms)
            + " Proportion" + DimLineScore.Format(Proportion) + " Unique" + DimLineScore.Format(Unique) + " Overlap" + DimLineScore.Format(Overlap)
            + " Shift" + DimLineScore.Format(Shift) + " Length" + DimLineScore.Format(Length)
            + " Proximity" + DimLineScore.Format(Proximity)
            + " OwnWall" + DimLineScore.Format(OwnWall)
            + " DensityRows" + DimLineScore.Format(DensityRows) + " TextMargin" + DimLineScore.Format(TextMargin)
            + " Collinearity" + DimLineScore.Format(Collinearity) + " SharedFaces" + DimLineScore.Format(SharedFaces)
            + " WallBetween" + DimLineScore.Format(WallBetween)
            + " ReachShare=" + DimLineScore.Format(ReachShare);

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
