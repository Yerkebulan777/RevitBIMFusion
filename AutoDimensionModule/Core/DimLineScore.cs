using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Счёт линии: сумма пяти коэффициентов ∈ [0; 1], больше — лучше. Total ∈ [0; 5].
// Жадная склейка выбирает соседа, выбор победителя — линию пары. Длина — только ничья выбора победителя.
internal readonly record struct DimLineScore(
    double Weight,
    double Gap,
    double Area,
    double Center,
    int References,
    double LengthMm)
{
    internal const int MissingWallGapMm = 5000;
    private const double MinGapMm = 500;
    private const double MaxCenterMm = 5000;
    // Изопериметрическая площадь квадрата πS/4: 2,5 м² — 0, 25 м² — 1.
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    // Помещений нет — середина шкалы площади и центра.
    private const double NoRooms = 0.5;

    public double Density => DensityShare(RefsPerMetre);

    public double Total => Weight + Gap + Area + Center + Density;

    public double RefsPerMetre => DimensionReferenceDensity.PerMetre(References, LengthMm);

    // Шаг граней не больше ReferenceCriticalSpacingMm: линия уже плотная, жадная склейка её не трогает.
    public bool Critical => RefsPerMetre >= 1000 / DimensionThresholds.ReferenceCriticalSpacingMm;

    // int.MaxValue — стены по лучу нет.
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MissingWallGapMm : wallGapMm;

    // weight — коэффициент веса (у склейки — среднее родителей). isoFtSq и centerMm — по помещениям линии.
    internal static DimLineScore Of(
        double weight,
        int wallGapMm,
        IReadOnlyCollection<double> isoFtSq,
        IReadOnlyCollection<double> centerMm,
        int references,
        double lengthMm)
        => new(
            weight,
            Ramp(GapMm(wallGapMm), MinGapMm, MissingWallGapMm),
            isoFtSq.Count == 0 ? NoRooms : AreaShare(isoFtSq.Min()),
            centerMm.Count == 0 ? NoRooms : centerMm.Average(static mm => 1 - Ramp(mm, 0, MaxCenterMm)),
            references,
            lengthMm);

    // Insulation — 1, Invisible — 0.
    internal static double WeightShare(BoundaryWeight weight)
        => (double)(BoundaryWeight.Invisible - weight) / (BoundaryWeight.Invisible - BoundaryWeight.Insulation);

    // Лучшая плотность — одна грань на ReferenceBestSpacingMm. Плотнее или реже — отношение меньшей к большей. Граней нет — 0.
    internal static double DensityShare(double refsPerMetre)
    {
        double best = 1000 / DimensionThresholds.ReferenceBestSpacingMm;
        return refsPerMetre <= 0 ? 0 : Math.Min(refsPerMetre / best, best / refsPerMetre);
    }

    private static double AreaShare(double isoFtSq)
        => Ramp(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2);

    private static double Ramp(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    // > 0 — left, < 0 — right, 0 — ничья. |разность сумм| < DimLineScoreTieShare — решает доля длин, тот же порог.
    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        if (!Tied(total))
        {
            return Math.Sign(total);
        }

        double length = LengthShare(left.LengthMm, right.LengthMm);
        return Tied(length) ? 0 : Math.Sign(length);
    }

    private static bool Tied(double share) => Math.Abs(share) < DimensionThresholds.DimLineScoreTieShare;

    private static double LengthShare(double left, double right)
    {
        double max = Math.Max(left, right);
        return max <= 0 ? 0 : (left - right) / max;
    }

    // DIM.log: сумма и пять коэффициентов.
    public override string ToString()
        => Format(Total) + " (w" + Format(Weight) + " g" + Format(Gap) + " a" + Format(Area)
            + " c" + Format(Center) + " d" + Format(Density) + " ref/m " + Format(RefsPerMetre) + ")";

    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        return "#" + leftId + verdict + "#" + rightId + " " + pass + " " + left + " / " + right
            + " len " + Format(left.LengthMm) + "/" + Format(right.LengthMm);
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
