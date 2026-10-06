using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Счёт линии: сумма десяти коэффициентов ∈ [0; 1], больше — лучше.
// Коллинеарная и жадная склейка выбирают соседа, выбор победителя — линию пары.
// Близость, помещения, стена между и нормали — у склейки пары; линия без пары имеет 0.
// CrowdedCount — тесные размеры (DimensionReferenceDensity), больше нуля — линия критически плотная. Счёт без граней — 0.
internal readonly record struct DimLineScore(
    double Weight,
    double Gap,
    double Area,
    double Center,
    double DensityStepMm,
    double LengthMm,
    double Proximity = 0,
    double Rooms = 0,
    double Between = 0,
    double Shift = 0,
    int CrowdedCount = 0)
{
    internal const int MissingFaceGapMm = 5000;
    private const double MinGapMm = 500;
    private const double BestCenterMm = 500;
    private const double MaxCenterMm = 5000;
    private const double ShortLengthMm = 500;
    private const double LongLengthMm = 5000;
    private const double BestPairGapMm = 15;
    private const double MaxPairGapMm = 1500;
    // Изопериметрическая площадь квадрата πS/4: 2,5 м² — 0, 25 м² — 1.
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    // Помещений нет — середина шкалы площади. Центр — 0.
    private const double NoRooms = 0.5;

    // Шаг плотности: S = CriticalDensityStepMm и меньше — 0, средний 3S и больше — 1. Критический — строго меньше S.
    // Средняя — тот же расчёт с 3S: у n подряд средняя длина не меньше n · 3S.
    public double Density => Ramp(
        DensityStepMm,
        DimensionThresholds.CriticalDensityStepMm,
        DimensionThresholds.CriticalDensityStepMm * 3);

    public double Length => Ramp(LengthMm, ShortLengthMm, LongLengthMm);

    // Линия критически плотная (DimensionReferenceDensity). Жадная склейка отбрасывает результат, который стал таким, хотя ни одна линия пары ещё не была.
    public bool IsCritical => DimensionReferenceDensity.IsCriticalCount(CrowdedCount);

    public double Total => Weight + Gap + Area + Center + Density + Length + Proximity + Rooms + Between + Shift;

    // int.MaxValue — стены по лучу нет.
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MissingFaceGapMm : wallGapMm;

    // weight — коэффициент веса (у склейки — среднее родителей). minIsoFtSq и worstCenterShare — худшие по помещениям линии (наименьшая площадь, самый дальний центр), null — помещений нет.
    // density — шаг и тесные размеры граней (DimensionReferenceDensity.Measure).
    internal static DimLineScore Of(
        double weight,
        int wallGapMm,
        double? minIsoFtSq,
        double? worstCenterShare,
        DimensionReferenceDensity.Profile density,
        double lengthMm)
        => new(
            weight,
            Ramp(GapMm(wallGapMm), MinGapMm, MissingFaceGapMm),
            minIsoFtSq is double iso ? AreaShare(iso) : NoRooms,
            worstCenterShare ?? 0,
            density.StepMm,
            lengthMm,
            CrowdedCount: density.CrowdedCount);

    // Расстояние от центра помещения до линии: BestCenterMm и ближе — 1, MaxCenterMm и дальше — 0.
    internal static double CenterShare(double centerMm) => 1 - Ramp(centerMm, BestCenterMm, MaxCenterMm);

    // Insulation — 1, Invisible — 0.
    internal static double WeightShare(BoundaryWeight weight)
        => (double)(BoundaryWeight.Invisible - weight) / (BoundaryWeight.Invisible - BoundaryWeight.Insulation);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm и дальше — 0.
    internal static double ProximityShare(double gapMm) => 1 - Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    // Пара: 0 — у любой линии нет помещения; 1 — общее; 0,5 — разные.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    // Параллельная стена между линиями пары. coverage — наибольшая доля отрезка одной из линий под стенами
    // (RoomHoleGridReach.WallBetweenCoverage). Полностью — 0; от половины и до полного — 0,5; меньше половины или стен нет — 1.
    internal static double BetweenShare(double coverage) => coverage >= 1 ? 0 : coverage >= 0.5 ? 0.5 : 1;

    // Нормали сдвига пары: в одну сторону — 1, встречные — 0. Нет пары — 0.
    internal static double ShiftShare(bool opposes) => opposes ? 0 : 1;

    internal DimLineScore WithPair(double gapMm, double rooms, double between, double shift)
        => this with { Proximity = ProximityShare(gapMm), Rooms = rooms, Between = between, Shift = shift };

    private static double AreaShare(double isoFtSq)
        => Ramp(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2);

    private static double Ramp(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    // > 0 — left, < 0 — right, 0 — ничья: |разность сумм| < DimLineScoreTieShare, остаются обе.
    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        return Math.Abs(total) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(total);
    }

    // DIM.log: сумма, десять коэффициентов, шаг плотности; тесные — если есть.
    public override string ToString()
        => Format(Total) + " (w" + Format(Weight) + " g" + Format(Gap) + " a" + Format(Area)
            + " c" + Format(Center) + " d" + Format(Density) + " l" + Format(Length) + " p" + Format(Proximity)
            + " r" + Format(Rooms) + " b" + Format(Between) + " s" + Format(Shift) + " densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + ")";

    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        string tie = sign == 0 ? " tie Δ" + Format(Math.Abs(left.Total - right.Total)) : "";
        return "#" + leftId + verdict + "#" + rightId + " " + pass + tie + " " + left + " / " + right
            + " len " + Format(left.LengthMm) + "/" + Format(right.LengthMm);
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
