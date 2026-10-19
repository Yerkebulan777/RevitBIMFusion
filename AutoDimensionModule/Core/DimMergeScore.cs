namespace AutoDimensionModule.Core;

// Качество результата склейки 11 в выбранной позиции оси; общие замеры линии — DimLineScore.
internal readonly record struct DimMergeScore
{
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private static readonly double GoldenRatioLn = Math.Log((1 + Math.Sqrt(5)) / 2);

    internal double Proportion { get; init; }

    internal double Unique { get; init; }

    internal double Length { get; init; }

    internal double OwnWall { get; init; }

    // Ряды — только журнал и штраф TextMargin при ухудшении запаса.
    internal double DensityRows { get; init; }

    // Запас текста результата против худшего родителя при тех же препятствиях.
    internal double TextMargin { get; init; }

    public double Total => TextMargin + Proportion + Unique + Length + OwnWall;

    internal static double OwnWallShare(double gapMm)
    {
        double best = DimensionThresholds.PairOwnWallBestGapMm;
        double penalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        return penalty <= best ? gapMm <= best ? 1 : -1 : 1 - 2 * DimLineScore.Ramp(gapMm, best, penalty);
    }

    internal static double LengthShare(double lengthMm) => DimLineScore.Ramp(lengthMm, ShortLineMm, LongLineMm);

    // Расстояния от линии до стен по обе стороны; единицы и порядок сторон не влияют.
    internal static double ProportionShare(double forwardGap, double backwardGap)
    {
        if (forwardGap <= 0 || backwardGap <= 0)
        {
            return 0;
        }

        double ratioLn = Math.Log(Math.Max(forwardGap, backwardGap) / Math.Min(forwardGap, backwardGap));
        // При равных глубинах отклонение равно ln(φ): центр получает половину балла.
        return 1 - Math.Min(1, Math.Abs(ratioLn - GoldenRatioLn) / (2 * GoldenRatioLn));
    }

    internal string Factors()
        => "Proportion=" + DimLineScore.Format(Proportion) + " + Unique=" + DimLineScore.Format(Unique)
            + " + Length=" + DimLineScore.Format(Length) + " + OwnWall=" + DimLineScore.Format(OwnWall)
            + " + TextMargin=" + DimLineScore.Format(TextMargin)
            + "; DensityRows=" + DimLineScore.Format(DensityRows) + " (вне суммы)";

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
