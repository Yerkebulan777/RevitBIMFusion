using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// Счёт пары двух линий: сумма девяти коэффициентов (r b h u p s e t f; p, s, e, t, f ∈ [-1; 1], остальные ∈ [0; 1]), больше — лучше.
// Только склейка 10: пара двух линий. На DimLine не пишется.
// Счёт склейки = DimLineScore склейки + DimPairScore пары, до 16.
internal readonly record struct DimPairScore(
    double Proximity,
    double Rooms,
    double Between,
    double Shift,
    double WeightMatch)
{
    private const double BestPairGapMm = 15;
    private const double MaxPairGapMm = 1500;
    private const double PenaltyPairGapMm = 3000;
    // Логарифмы отношений (большая сторона к меньшей): квадрат, A-формат, золотое сечение, двойной квадрат.
    private static readonly double[] ProportionsLn = [0, Math.Log(Math.Sqrt(2)), Math.Log((1 + Math.Sqrt(5)) / 2), Math.Log(2)];
    // Допуск пропорции в натуральном логарифме отношения (≈ ±16 %): дальше от каждой — 0.
    private const double ProportionToleranceLn = 0.15;

    // h (harmony): пропорция линии склейки к поперечному просвету между стенами (ProportionShare).
    internal double Proportion { get; init; }

    // u (union): доля граней склейки, которые уже есть у других линий (FaceUsage.SharedShare).
    internal double Shared { get; init; }

    internal double DensityRows { get; init; }

    internal double WallBuffer { get; init; }

    public double Total => Proximity + Rooms + Between + Shift + WeightMatch + DensityRows + WallBuffer + Proportion + Shared;

    // gapMm — |Δperp| пары, weight — совпадение веса линий (WeightShare).
    internal static DimPairScore Of(double gapMm, double rooms, double between, double shift, double weight)
        => new(ProximityShare(gapMm), rooms, between, shift, weight);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm — 0, PenaltyPairGapMm и дальше — штраф −1.
    internal static double ProximityShare(double gapMm)
        => Math.Abs(gapMm) >= PenaltyPairGapMm ? -1 : 1 - DimLineScore.Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    // 0 — у любой линии нет помещения; 1 — общее; 0,5 — разные.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    // Параллельная стена между линиями пары. coverage — WallBetweenCoverage; ≥½ → 0,5, иначе 1.
    // Шлюз мм — у WallBetween / WallBetweenMaxMm, не здесь.
    internal static double BetweenShare(double coverage) =>
        coverage >= DimensionThresholds.WallBetweenMaxShare - DimensionThresholds.WallBetweenShareTolerance ? 0.5 : 1;

    // Нормали сдвига пары: в одну сторону — 1, встречные — -1 (нуля нет).
    internal static double ShiftShare(bool opposes) => !opposes ? 1 : -1;

    // Вес линий пары: совпадает — 1, разный — 0, Insulation с любым другим весом — -1.
    internal static double WeightShare(BoundaryWeight left, BoundaryWeight right)
        => left == right ? 1
            : left != BoundaryWeight.Insulation && right != BoundaryWeight.Insulation ? 0 : -1;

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
        => "r" + DimLineScore.Format(Rooms) + " b" + DimLineScore.Format(Between)
            + " h" + DimLineScore.Format(Proportion) + " u" + DimLineScore.Format(Shared)
            + " p" + DimLineScore.Format(Proximity) + " s" + DimLineScore.Format(Shift)
            + " e" + DimLineScore.Format(WeightMatch)
            + " t" + DimLineScore.Format(DensityRows) + " f" + DimLineScore.Format(WallBuffer);

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
