namespace AutoDimensionModule.Core;

// Качество результата склейки 11 в выбранной позиции оси; общие замеры линии — DimLineScore.
internal readonly record struct DimMergeScore
{
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private const double ProportionToleranceLn = 0.15;
    // Логарифмы отношений: квадрат, A-формат, золотое сечение, двойной квадрат.
    private static readonly double[] ProportionsLn = [0, Math.Log(Math.Sqrt(2)), Math.Log((1 + Math.Sqrt(5)) / 2), Math.Log(2)];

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

    // spanMm — просвет между стенами; без него пропорция не оценивается.
    internal static double ProportionShare(double lengthMm, double spanMm)
    {
        if (lengthMm <= 0 || spanMm <= 0)
        {
            return 0;
        }

        double ratioLn = Math.Log(Math.Max(lengthMm, spanMm) / Math.Min(lengthMm, spanMm));
        double nearest = double.MaxValue;
        foreach (double proportionLn in ProportionsLn)
        {
            nearest = Math.Min(nearest, Math.Abs(ratioLn - proportionLn));
        }

        return 1 - Math.Min(1, nearest / ProportionToleranceLn);
    }

    internal string Factors()
        => "Proportion" + DimLineScore.Format(Proportion) + " Unique" + DimLineScore.Format(Unique)
            + " Length" + DimLineScore.Format(Length) + " OwnWall" + DimLineScore.Format(OwnWall)
            + " DensityRows" + DimLineScore.Format(DensityRows) + " TextMargin" + DimLineScore.Format(TextMargin);

    public override string ToString() => DimLineScore.Format(Total) + " (" + Factors() + ")";
}
