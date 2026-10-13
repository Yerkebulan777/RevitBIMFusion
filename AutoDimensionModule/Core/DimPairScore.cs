using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// Счёт пары двух линий: сумма семи коэффициентов (p r b s e t f; s ∈ {-1; 1}, остальные ∈ [0; 1]), больше — лучше.
// Только склейка 10: пара двух линий. На DimLine не пишется.
// Счёт склейки = DimLineScore склейки + DimPairScore пары, до 14.
internal readonly record struct DimPairScore(
    double Proximity,
    double Rooms,
    double Between,
    double Shift,
    double WeightMatch)
{
    private const double BestPairGapMm = 15;
    private const double MaxPairGapMm = 1500;

    internal double DensityRows { get; init; }

    internal double WallBuffer { get; init; }

    public double Total => Proximity + Rooms + Between + Shift + WeightMatch + DensityRows + WallBuffer;

    // gapMm — |Δperp| пары, weight — совпадение веса линий (WeightShare).
    internal static DimPairScore Of(double gapMm, double rooms, double between, double shift, double weight)
        => new(ProximityShare(gapMm), rooms, between, shift, weight);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm и дальше — 0.
    internal static double ProximityShare(double gapMm) => 1 - DimLineScore.Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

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

    // Счёт склейки ниже minScore — отказ: те же буквы, сначала линия, затем пара.
    internal string Factors()
        => "p" + DimLineScore.Format(Proximity) + " r" + DimLineScore.Format(Rooms) + " b" + DimLineScore.Format(Between)
            + " s" + DimLineScore.Format(Shift) + " e" + DimLineScore.Format(WeightMatch)
            + " t" + DimLineScore.Format(DensityRows) + " f" + DimLineScore.Format(WallBuffer);

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
