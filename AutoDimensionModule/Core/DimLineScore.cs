namespace AutoDimensionModule.Core;

// Победитель пары DimLine в отсевах 5.1 Holes, 5.2 Shared, 5.4 Extra. Все параметры — «больше лучше»:
// WeightRank (Insulation = 5 … Invisible = 1), WallGapMm, число BoundaryElementId, длина, средняя iso-площадь комнат.
// Каждый даёт долю ∈ [−1; 1], решает знак среднего; |среднее| < DimLineScoreTieShare — ничья.
internal readonly record struct DimLineScore(
    int WeightRank,
    int WallGapMm,
    int ElementCount,
    double LengthMm,
    double MeanIsoFtSq)
{
    private const int CriteriaCount = 5;

    // Ранги 1…5: каждый шаг приоритета весит одинаково.
    private const double WeightRankRange = 4;

    // > 0 — побеждает left, < 0 — right, 0 — ничья.
    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double mean = (((left.WeightRank - right.WeightRank) / WeightRankRange)
            + WallGapShare(left.WallGapMm, right.WallGapMm)
            + Share(left.ElementCount, right.ElementCount)
            + Share(left.LengthMm, right.LengthMm)
            + Share(left.MeanIsoFtSq, right.MeanIsoFtSq)) / CriteriaCount;

        return Math.Abs(mean) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(mean);
    }

    // int.MaxValue — стена не найдена, зазор неизвестен: критерий не голосует.
    private static double WallGapShare(int left, int right) =>
        left == int.MaxValue || right == int.MaxValue ? 0 : Share(left, right);

    private static double Share(double left, double right)
    {
        double max = Math.Max(left, right);
        return max <= 0 ? 0 : (left - right) / max;
    }
}
