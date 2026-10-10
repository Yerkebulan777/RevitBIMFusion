using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Счёт одной линии: сумма восьми коэффициентов ∈ [0; 1] (w g a c d o l k), больше — лучше.
// Пишется в DimLine.Score; 07 и выбор победителя сравнивают его у двух линий. Пару двух линий оценивает DimPairScore.
// CrowdedCount — тесные размеры (DimensionReferenceDensity), больше нуля — линия критически плотная. Счёт без граней — 0.
internal readonly record struct DimLineScore(
    double Weight,
    double Gap,
    double Area,
    double Center,
    double DensityStepMm,
    double OwnWall = 0,
    int CrowdedCount = 0,
    double LengthMm = 0,
    int CollisionCount = 0)
{
    internal const int MissingFaceGapMm = 5000;
    private const double MinGapMm = 500;
    private const double BestCenterMm = 500;
    private const double MaxCenterMm = 5000;
    private const double BestOwnWallMm = 150;
    private const double MaxOwnWallMm = 1500;
    // Длина линии: длиннее — лучше. 500 мм и короче — 0, 5000 мм и длиннее — 1.
    private const double ShortLineMm = 500;
    private const double LongLineMm = 5000;
    // Изопериметрическая площадь квадрата πS/4: 2,5 м² — 0, 25 м² — 1.
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    // Помещений нет — середина шкалы площади. Центр — 0. Своих параллельных стен нет — середина шкалы o.
    private const double NoRooms = 0.5;
    private const double NoOwnWalls = 0.5;
    // Коллизии — стены и колонны, которые линия режет. BestCollisions и меньше — 1, WorstCollisions и больше — 0.
    private const int BestCollisions = 1;
    internal const int WorstCollisions = 10;

    // Плотность граней: только 0 или 1. Критически плотная (IsCritical — тесные размеры есть) — 0, иначе 1.
    public double Density => IsCritical ? 0 : 1;

    // Линия критически плотная (DimensionReferenceDensity): коэффициент плотности d = 0.
    public bool IsCritical => CrowdedCount > 0;

    // Длина линии: ShortLineMm и короче — 0, LongLineMm и длиннее — 1.
    public double Length => Ramp(LengthMm, ShortLineMm, LongLineMm);

    // Коллизии: 1 при BestCollisions и меньше, 0 при WorstCollisions и больше, между — линейно.
    public double Collision => 1 - Ramp(CollisionCount, BestCollisions, WorstCollisions);

    public double Total => Weight + Gap + Area + Center + Density + OwnWall + Length + Collision;

    // int.MaxValue — стены по лучу нет.
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MissingFaceGapMm : wallGapMm;

    // weight — коэффициент веса (у склейки — среднее родителей). isoFtSq — средняя изопериметрическая площадь, null — помещений нет. centerShare — средний коэффициент центра, 0 если помещений нет.
    // density — шаг и тесные размеры граней (DimensionReferenceDensity.Measure). lengthMm — длина линии. ownWallMeanMm — среднее до своих параллельных стен, null — своих нет.
    // collisionCount — стены и колонны, которые режет линия (PlanHostSnapshot.CollisionCount).
    internal static DimLineScore Of(
        double weight,
        int wallGapMm,
        double? isoFtSq,
        double centerShare,
        DimensionReferenceDensity.Profile density,
        double lengthMm,
        int? ownWallMeanMm = null,
        int collisionCount = 0)
        => new(
            weight,
            Ramp(GapMm(wallGapMm), MinGapMm, MissingFaceGapMm),
            isoFtSq is double iso ? AreaShare(iso) : NoRooms,
            centerShare,
            density.StepMm,
            OwnWall: OwnWallShare(ownWallMeanMm),
            CrowdedCount: density.CrowdedCount,
            LengthMm: lengthMm,
            CollisionCount: collisionCount);

    // Расстояние от центра помещения до линии: BestCenterMm и ближе — 1, MaxCenterMm и дальше — 0.
    internal static double CenterShare(double centerMm) => 1 - Ramp(centerMm, BestCenterMm, MaxCenterMm);

    // Среднее до своих параллельных стен: BestOwnWallMm и ближе — 1, MaxOwnWallMm и дальше — 0. Своих нет — NoOwnWalls.
    internal static double OwnWallShare(int? meanMm)
        => meanMm is int mm ? 1 - Ramp(mm, BestOwnWallMm, MaxOwnWallMm) : NoOwnWalls;

    // Insulation — 1, Invisible — 0.
    internal static double WeightShare(BoundaryWeight weight)
        => (double)(BoundaryWeight.Invisible - weight) / (BoundaryWeight.Invisible - BoundaryWeight.Insulation);

    private static double AreaShare(double isoFtSq)
        => Ramp(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2);

    internal static double Ramp(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    // > 0 — left, < 0 — right, 0 — ничья: |разность сумм| < DimLineScoreTieShare, остаются обе.
    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        return Math.Abs(total) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(total);
    }

    // DIM.log: сумма, восемь коэффициентов, шаг плотности; тесные — если есть.
    public override string ToString()
        => Format(Total) + " (" + Factors() + " densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + ")";

    // Отказ по порогу склейки: те же восемь букв, без шага плотности.
    internal string Factors()
        => "w" + Format(Weight) + " g" + Format(Gap) + " a" + Format(Area)
            + " c" + Format(Center) + " d" + Format(Density) + " o" + Format(OwnWall) + " l" + Format(Length)
            + " k" + Format(Collision);

    // Длины в логе — для сверки: длина в счёт одной линии входит (l).
    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right, double leftLengthMm, double rightLengthMm)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        string tie = sign == 0 ? " tie Δ" + Format(Math.Abs(left.Total - right.Total)) : "";
        return "#" + leftId + verdict + "#" + rightId + " " + pass + tie + " " + left + " / " + right
            + " len " + Format(leftLengthMm) + "/" + Format(rightLengthMm);
    }

    internal static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
