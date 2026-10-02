using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Победитель пары на шаге Выбор победителя. Больше лучше: WallGap, плотность references, наименьшая изопериметрическая площадь.
// Доля ∈ [−1; 1]. Знак среднего решает. Ничья по среднему — соотношение длин, та же доля порога.
internal readonly record struct DimLineScore(
    int WallGapMm,
    int References,
    double LengthMm,
    double MinIsoFtSq)
{
    internal const int MissingWallGapMm = 5000;
    private const int CriteriaCount = 3;

    private double RefsPerMetre => DimensionReferenceDensity.PerMetre(References, LengthMm);

    // int.MaxValue — стены по лучу нет. Помещений нет — квадрат 5 м².
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MissingWallGapMm : wallGapMm;

    internal static DimLineScore Of(int wallGapMm, int references, double lengthMm, bool hasRooms, double minIsoFtSq)
        => new(GapMm(wallGapMm), references, lengthMm, hasRooms ? minIsoFtSq : RoomIsoperimetricArea.MissingSquareFtSq);

    // > 0 — left, < 0 — right, 0 — ничья.
    public static int Compare(DimLineScore left, DimLineScore right) => SharesOf(left, right).Sign;

    // Строка DIM.log. Площадь — м².
    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right)
    {
        Shares shares = SharesOf(left, right);
        char verdict = shares.Sign > 0 ? '>' : shares.Sign < 0 ? '<' : '=';
        return "#" + leftId + verdict + "#" + rightId + " " + pass
            + " gap " + left.WallGapMm.ToString(CultureInfo.InvariantCulture)
            + "/" + right.WallGapMm.ToString(CultureInfo.InvariantCulture) + " " + Signed(shares.Gap)
            + " ref/m " + left.RefsPerMetre.ToString("0.##", CultureInfo.InvariantCulture)
            + "/" + right.RefsPerMetre.ToString("0.##", CultureInfo.InvariantCulture) + " " + Signed(shares.Density)
            + " area " + AreaM2(left.MinIsoFtSq) + "/" + AreaM2(right.MinIsoFtSq) + " " + Signed(shares.Area)
            + " len " + left.LengthMm.ToString("0.##", CultureInfo.InvariantCulture)
            + "/" + right.LengthMm.ToString("0.##", CultureInfo.InvariantCulture) + " " + Signed(shares.Length)
            + " mean " + Signed(shares.Mean);
    }

    private readonly record struct Shares(double Gap, double Density, double Area, double Length)
    {
        public double Mean => (Gap + Density + Area) / CriteriaCount;

        // Длина не в среднем: только когда три доли не выбрали.
        public int Sign => Tied(Mean) ? (Tied(Length) ? 0 : Math.Sign(Length)) : Math.Sign(Mean);

        private static bool Tied(double share) => Math.Abs(share) < DimensionThresholds.DimLineScoreTieShare;
    }

    private static Shares SharesOf(DimLineScore left, DimLineScore right) => new(
        Share(left.WallGapMm, right.WallGapMm),
        Share(left.RefsPerMetre, right.RefsPerMetre),
        Share(left.MinIsoFtSq, right.MinIsoFtSq),
        Share(left.LengthMm, right.LengthMm));

    private static double Share(double left, double right)
    {
        double max = Math.Max(left, right);
        return max <= 0 ? 0 : (left - right) / max;
    }

    private static string AreaM2(double ftSq)
        => UnitManager.FootSqToMeterSq(ftSq).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Signed(double value)
        => value.ToString("+0.00;-0.00;0", CultureInfo.InvariantCulture);
}
