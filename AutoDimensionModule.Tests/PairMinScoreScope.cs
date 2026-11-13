using AutoDimensionModule.Core;

namespace AutoDimensionModule.Tests;

internal sealed class PairMinScoreScope : IDisposable
{
    private readonly double _saved = DimensionThresholds.MergePairMinScore;

    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;

    private readonly double _savedMergeMaxPerp = DimensionThresholds.MergeMaxPerpMm;

    // Тесты механики склейки проверяют геометрию и стены при мягких минимумах, а не сами пороги: линия — -5, пара — 0.
    internal PairMinScoreScope(double lineMin = -5, double pairMin = 0, double? maxPerp = null)
    {
        if (maxPerp is double limit)
        {
            DimensionThresholds.MergeMaxPerpMm = limit;
        }
        DimensionThresholds.MergeLineMinScore = lineMin;
        DimensionThresholds.MergePairMinScore = pairMin;
    }

    // Минимумы склейки до 2026-10-26 (линия 2,5, пара 3,5): на них написаны тесты границ порогов.
    internal static PairMinScoreScope Legacy()
        => new(lineMin: 2.5, pairMin: 3.5);

    public void Dispose()
    {
        DimensionThresholds.MergeMaxPerpMm = _savedMergeMaxPerp;
        DimensionThresholds.MergePairMinScore = _saved;
        DimensionThresholds.MergeLineMinScore = _savedLine;
    }
}
