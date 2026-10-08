namespace AutoDimensionModule.Core;

// Счёт пары двух линий: сумма пяти коэффициентов ∈ [0; 1] (p r b s l), больше — лучше.
// Только склейка 09 и 10: пара двух линий и длина их общей линии (склейки). На DimLine не пишется.
// Счёт склейки = DimLineScore склейки + DimPairScore пары, до 11.
internal readonly record struct DimPairScore(
    double Proximity,
    double Rooms,
    double Between,
    double Shift,
    double LengthMm)
{
    private const double BestPairGapMm = 15;
    private const double MaxPairGapMm = 1500;
    private const double ShortLengthMm = 50;
    private const double LongLengthMm = 5000;

    // Длина общей линии пары: ShortLengthMm и короче — 0, LongLengthMm и длиннее — 1.
    public double Length => DimLineScore.Ramp(LengthMm, ShortLengthMm, LongLengthMm);

    public double Total => Proximity + Rooms + Between + Shift + Length;

    // gapMm — |Δperp| пары, lengthMm — длина общей линии (склейки).
    internal static DimPairScore Of(double gapMm, double rooms, double between, double shift, double lengthMm)
        => new(ProximityShare(gapMm), rooms, between, shift, lengthMm);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm и дальше — 0.
    internal static double ProximityShare(double gapMm) => 1 - DimLineScore.Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    // 0 — у любой линии нет помещения; 1 — общее; 0,5 — разные.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    // Параллельная стена между линиями пары. coverage — наибольшая доля отрезка одной из линий под стенами
    // (RoomHoleGridReach.WallBetweenCoverage). Ровно половина — 0,5; меньше половины или стен нет — 1.
    // Больше половины сюда не доходит: пару отсекает RoomHoleGridReach.WallBetween («через стену») до расчёта счёта.
    internal static double BetweenShare(double coverage) =>
        coverage >= DimensionThresholds.WallBetweenMaxShare - DimensionThresholds.WallBetweenShareTolerance ? 0.5 : 1;

    // Нормали сдвига пары: в одну сторону — 1, встречные — 0.
    internal static double ShiftShare(bool opposes) => opposes ? 0 : 1;

    // Счёт склейки ниже minScore — отказ: те же буквы, сначала линия, затем пара.
    internal string Factors()
        => "p" + DimLineScore.Format(Proximity) + " r" + DimLineScore.Format(Rooms) + " b" + DimLineScore.Format(Between)
            + " s" + DimLineScore.Format(Shift) + " l" + DimLineScore.Format(Length);

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
