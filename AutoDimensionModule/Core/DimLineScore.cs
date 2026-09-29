using System.Globalization;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Победитель пары Opposite. Все параметры — «больше лучше»:
// WallGapMm, DimensionReferenceDensity (references размера на погонный метр),
// наименьшая изопериметрическая площадь среди комнат линии.
// Каждый даёт долю ∈ [−1; 1], решает знак среднего; |среднее| < DimLineScoreTieShare — ничья.
internal readonly record struct DimLineScore(
    int WallGapMm,
    int References,
    double LengthMm,
    double MinIsoFtSq)
{
    private const int CriteriaCount = 3;
    private const double MissingWallGapFactor = 1.1;

    private double RefsPerMetre => DimensionReferenceDensity.PerMetre(References, LengthMm);

    // > 0 — побеждает left, < 0 — right, 0 — ничья.
    public static int Compare(DimLineScore left, DimLineScore right) => SharesOf(left, right).Sign;

    // Одна строка DIM.log: #12>#34 holes gap 800/400 +0.50 … mean +0.13. Площадь — м².
    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right)
    {
        Shares shares = SharesOf(left, right);
        char verdict = shares.Sign > 0 ? '>' : shares.Sign < 0 ? '<' : '=';
        return "#" + leftId + verdict + "#" + rightId + " " + pass
            + " gap " + Gap(left.WallGapMm) + "/" + Gap(right.WallGapMm) + " " + Signed(shares.Gap)
            + " ref/m " + left.RefsPerMetre.ToString("0.##", CultureInfo.InvariantCulture)
            + "/" + right.RefsPerMetre.ToString("0.##", CultureInfo.InvariantCulture) + " " + Signed(shares.Density)
            + " area " + AreaM2(left.MinIsoFtSq) + "/" + AreaM2(right.MinIsoFtSq) + " " + Signed(shares.Area)
            + " mean " + Signed(shares.Mean);
    }

    private readonly record struct Shares(double Gap, double Density, double Area)
    {
        public double Mean => (Gap + Density + Area) / CriteriaCount;

        public int Sign => Math.Abs(Mean) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(Mean);
    }

    private static Shares SharesOf(DimLineScore left, DimLineScore right) => new(
        WallGapShare(left.WallGapMm, right.WallGapMm),
        Share(left.RefsPerMetre, right.RefsPerMetre),
        Share(left.MinIsoFtSq, right.MinIsoFtSq));

    // int.MaxValue — стена не найдена: её зазор считается на 10 % выше, чем у соседней; у обеих — ничья.
    private static double WallGapShare(int left, int right)
    {
        bool leftMissing = left == int.MaxValue;
        bool rightMissing = right == int.MaxValue;
        if (leftMissing && rightMissing)
        {
            return 0;
        }

        double leftGap = leftMissing ? right * MissingWallGapFactor : left;
        double rightGap = rightMissing ? left * MissingWallGapFactor : right;
        return Share(leftGap, rightGap);
    }

    private static double Share(double left, double right)
    {
        double max = Math.Max(left, right);
        return max <= 0 ? 0 : (left - right) / max;
    }

    private static string Gap(int mm) => mm == int.MaxValue ? "na" : mm.ToString(CultureInfo.InvariantCulture);

    private static string AreaM2(double ftSq)
        => UnitManager.FootSqToMeterSq(ftSq).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Signed(double value)
        => value.ToString("+0.00;-0.00;0", CultureInfo.InvariantCulture);
}
