using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Счёт линии: сумма девяти коэффициентов ∈ [0; 1], больше — лучше.
// Коллинеарная и жадная склейка выбирают соседа, выбор победителя — линию пары.
// Близость, помещения и стена между — у склейки пары; линия без пары имеет 0.
internal readonly record struct DimLineScore(
    double Weight,
    double Gap,
    double Area,
    double Center,
    double DensityStepMm,
    double LengthMm,
    double Proximity = 0,
    double Rooms = 0,
    double Between = 0)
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
    // Средняя — тот же расчёт с 3S: n подряд не длиннее n · 3S.
    public double Density => Ramp(
        DensityStepMm,
        DimensionThresholds.CriticalDensityStepMm,
        DimensionThresholds.CriticalDensityStepMm * 3);

    public double Length => Ramp(LengthMm, ShortLengthMm, LongLengthMm);

    public double Total => Weight + Gap + Area + Center + Density + Length + Proximity + Rooms + Between;

    // DensityStepMm — DimensionReferenceDensity.StepMm. Меньше CriticalDensityStepMm (n ≤ 5 размеров подряд
    // каждый короче n · S: один < S, два < 2S, три < 3S, …) — критическая; ровно n · S (три по 150 мм) — нет.
    // Жадная склейка не делает плотность критической или хуже худшей из пары. Коллинеарная порог не режет.
    public bool IsCriticallyDense => DensityStepMm < DimensionThresholds.CriticalDensityStepMm;

    // 10: наименьший допустимый шаг плотности склейки пары — CriticalDensityStepMm, а если одна из пары уже критическая — её шаг.
    // Склейка не становится критической и не плотнее худшей из пары: общая стена в торце даёт склейке меньше граней, чем у пары.
    // Счёта нет — линия шаг не ограничивает.
    internal static double JoinDensityBoundMm(DimLineScore? left, DimLineScore? right)
        => Math.Min(
            DimensionThresholds.CriticalDensityStepMm,
            Math.Min(left?.DensityStepMm ?? double.PositiveInfinity, right?.DensityStepMm ?? double.PositiveInfinity));

    // int.MaxValue — стены по лучу нет.
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MissingFaceGapMm : wallGapMm;

    // weight — коэффициент веса (у склейки — среднее родителей). minIsoFtSq и worstCenterShare — худшие по помещениям линии (наименьшая площадь, самый дальний центр), null — помещений нет.
    // densityStepMm — шаг плотности граней (DimensionReferenceDensity.StepMm).
    internal static DimLineScore Of(
        double weight,
        int wallGapMm,
        double? minIsoFtSq,
        double? worstCenterShare,
        double densityStepMm,
        double lengthMm)
        => new(
            weight,
            Ramp(GapMm(wallGapMm), MinGapMm, MissingFaceGapMm),
            minIsoFtSq is double iso ? AreaShare(iso) : NoRooms,
            worstCenterShare ?? 0,
            densityStepMm,
            lengthMm);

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

    internal DimLineScore WithPair(double gapMm, double rooms, double between)
        => this with { Proximity = ProximityShare(gapMm), Rooms = rooms, Between = between };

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

    // DIM.log: сумма и девять коэффициентов.
    public override string ToString()
        => Format(Total) + " (w" + Format(Weight) + " g" + Format(Gap) + " a" + Format(Area)
            + " c" + Format(Center) + " d" + Format(Density) + " l" + Format(Length) + " p" + Format(Proximity)
            + " r" + Format(Rooms) + " b" + Format(Between) + " densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm) + ")";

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
