using System.Globalization;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Победитель пары DimLine в отсевах Holes, Shared и Extra. Все параметры — «больше лучше»:
// WeightRank (Insulation = 5 … Invisible = 1), WallGapMm, число BoundaryElementId, длина,
// наибольшая изопериметрическая площадь одной комнаты линии.
// Каждый даёт долю ∈ [−1; 1], решает знак среднего; |среднее| < DimLineScoreTieShare — ничья.
internal readonly record struct DimLineScore(
    int WeightRank,
    int WallGapMm,
    int ElementCount,
    double LengthMm,
    double MaxIsoFtSq)
{
    private const int CriteriaCount = 5;

    // Ранги 1…5: каждый шаг приоритета весит одинаково.
    private const double WeightRankRange = 4;

    // > 0 — побеждает left, < 0 — right, 0 — ничья.
    public static int Compare(DimLineScore left, DimLineScore right) => SharesOf(left, right).Sign;

    // Одна строка DIM.log: #12>#34 holes w 5/3 +0.50 … mean +0.35. Площадь — м².
    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right)
    {
        Shares shares = SharesOf(left, right);
        char verdict = shares.Sign > 0 ? '>' : shares.Sign < 0 ? '<' : '=';
        return "#" + leftId + verdict + "#" + rightId + " " + pass
            + " w " + left.WeightRank + "/" + right.WeightRank + " " + Signed(shares.Weight)
            + " gap " + Gap(left.WallGapMm) + "/" + Gap(right.WallGapMm) + " " + Signed(shares.Gap)
            + " id " + left.ElementCount + "/" + right.ElementCount + " " + Signed(shares.Count)
            + " len " + Mm(left.LengthMm) + "/" + Mm(right.LengthMm) + " " + Signed(shares.Length)
            + " area " + AreaM2(left.MaxIsoFtSq) + "/" + AreaM2(right.MaxIsoFtSq) + " " + Signed(shares.Area)
            + " mean " + Signed(shares.Mean);
    }

    private readonly record struct Shares(double Weight, double Gap, double Count, double Length, double Area)
    {
        public double Mean => (Weight + Gap + Count + Length + Area) / CriteriaCount;

        public int Sign => Math.Abs(Mean) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(Mean);
    }

    private static Shares SharesOf(DimLineScore left, DimLineScore right) => new(
        (left.WeightRank - right.WeightRank) / WeightRankRange,
        WallGapShare(left.WallGapMm, right.WallGapMm),
        Share(left.ElementCount, right.ElementCount),
        Share(left.LengthMm, right.LengthMm),
        Share(left.MaxIsoFtSq, right.MaxIsoFtSq));

    // int.MaxValue — стена не найдена, зазор неизвестен: критерий не голосует.
    private static double WallGapShare(int left, int right) =>
        left == int.MaxValue || right == int.MaxValue ? 0 : Share(left, right);

    private static double Share(double left, double right)
    {
        double max = Math.Max(left, right);
        return max <= 0 ? 0 : (left - right) / max;
    }

    private static string Gap(int mm) => mm == int.MaxValue ? "na" : mm.ToString(CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);

    private static string AreaM2(double ftSq)
        => UnitManager.FootSqToMeterSq(ftSq).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Signed(double value)
        => value.ToString("+0.00;-0.00;0", CultureInfo.InvariantCulture);
}
