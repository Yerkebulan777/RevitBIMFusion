using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Счёт линии: сумма одиннадцати коэффициентов ∈ [0; 1], больше — лучше.
// Коллинеарная и комбинированная склейка выбирают соседа, выбор победителя — линию пары.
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
    double OwnWall = 0,
    int CrowdedCount = 0)
{
    internal const int MissingFaceGapMm = 5000;
    private const double MinGapMm = 500;
    private const double BestCenterMm = 500;
    private const double MaxCenterMm = 5000;
    private const double ShortLengthMm = 50;
    private const double LongLengthMm = 5000;
    private const double BestPairGapMm = 15;
    private const double MaxPairGapMm = 1500;
    private const double BestOwnWallMm = 150;
    private const double MaxOwnWallMm = 1500;
    // Изопериметрическая площадь квадрата πS/4: 2,5 м² — 0, 25 м² — 1.
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    // Помещений нет — середина шкалы площади. Центр — 0. Своих параллельных стен нет — середина шкалы o.
    private const double NoRooms = 0.5;
    private const double NoOwnWalls = 0.5;

    // Плотность граней: только 0 или 1. Критически плотная (IsCritical — тесные размеры есть) — 0, иначе 1.
    public double Density => IsCritical ? 0 : 1;

    public double Length => Ramp(LengthMm, ShortLengthMm, LongLengthMm);

    // Линия критически плотная (DimensionReferenceDensity): коэффициент плотности d = 0.
    public bool IsCritical => CrowdedCount > 0;

    public double Total => Weight + Gap + Area + Center + Density + Length + Proximity + Rooms + Between + Shift + OwnWall;

    // int.MaxValue — стены по лучу нет.
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MissingFaceGapMm : wallGapMm;

    // weight — коэффициент веса (у склейки — среднее родителей). isoFtSq — средняя изопериметрическая площадь, null — помещений нет. centerShare — средний коэффициент центра, 0 если помещений нет.
    // density — шаг и тесные размеры граней (DimensionReferenceDensity.Measure). ownWallMeanMm — среднее до своих параллельных стен, null — своих нет.
    internal static DimLineScore Of(
        double weight,
        int wallGapMm,
        double? isoFtSq,
        double centerShare,
        DimensionReferenceDensity.Profile density,
        double lengthMm,
        int? ownWallMeanMm = null)
        => new(
            weight,
            Ramp(GapMm(wallGapMm), MinGapMm, MissingFaceGapMm),
            isoFtSq is double iso ? AreaShare(iso) : NoRooms,
            centerShare,
            density.StepMm,
            lengthMm,
            OwnWall: OwnWallShare(ownWallMeanMm),
            CrowdedCount: density.CrowdedCount);

    // Расстояние от центра помещения до линии: BestCenterMm и ближе — 1, MaxCenterMm и дальше — 0.
    internal static double CenterShare(double centerMm) => 1 - Ramp(centerMm, BestCenterMm, MaxCenterMm);

    // Среднее до своих параллельных стен: BestOwnWallMm и ближе — 1, MaxOwnWallMm и дальше — 0. Своих нет — NoOwnWalls.
    internal static double OwnWallShare(int? meanMm)
        => meanMm is int mm ? 1 - Ramp(mm, BestOwnWallMm, MaxOwnWallMm) : NoOwnWalls;

    // Insulation — 1, Invisible — 0.
    internal static double WeightShare(BoundaryWeight weight)
        => (double)(BoundaryWeight.Invisible - weight) / (BoundaryWeight.Invisible - BoundaryWeight.Insulation);

    // |Δperp| пары: BestPairGapMm и ближе — 1, MaxPairGapMm и дальше — 0.
    internal static double ProximityShare(double gapMm) => 1 - Ramp(Math.Abs(gapMm), BestPairGapMm, MaxPairGapMm);

    // Пара: 0 — у любой линии нет помещения; 1 — общее; 0,5 — разные.
    internal static double RoomsShare(bool leftHasRoom, bool rightHasRoom, bool sharesRoom)
        => !leftHasRoom || !rightHasRoom ? 0 : sharesRoom ? 1 : 0.5;

    // Параллельная стена между линиями пары. coverage — наибольшая доля отрезка одной из линий под стенами
    // (RoomHoleGridReach.WallBetweenCoverage). Ровно половина — 0,5; меньше половины или стен нет — 1.
    // Больше половины сюда не доходит: пару отсекает RoomHoleGridReach.WallBetween («через стену») до расчёта счёта.
    internal static double BetweenShare(double coverage) =>
        coverage >= DimensionThresholds.WallBetweenMaxShare - DimensionThresholds.WallBetweenShareTolerance ? 0.5 : 1;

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

    // DIM.log: сумма, одиннадцать коэффициентов, шаг плотности; тесные — если есть.
    public override string ToString()
        => Format(Total) + " (" + Factors() + " densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + ")";

    // Отказ по порогу: те же одиннадцать букв, без шага плотности.
    internal string Factors()
        => "w" + Format(Weight) + " g" + Format(Gap) + " a" + Format(Area)
            + " c" + Format(Center) + " d" + Format(Density) + " l" + Format(Length) + " p" + Format(Proximity)
            + " r" + Format(Rooms) + " b" + Format(Between) + " s" + Format(Shift) + " o" + Format(OwnWall);

    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        string tie = sign == 0 ? " tie Δ" + Format(Math.Abs(left.Total - right.Total)) : "";
        return "#" + leftId + verdict + "#" + rightId + " " + pass + tie + " " + left + " / " + right
            + " len " + Format(left.LengthMm) + "/" + Format(right.LengthMm);
    }

    internal static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
