using AutoDimensionModule.Core;

namespace AutoDimensionModule.Tests;

internal sealed class PairMinScoreScope : IDisposable
{
    private readonly double _saved = DimensionThresholds.MergePairMinScore;

    private readonly double _savedResult = DimensionThresholds.MergeResultMinScore;
    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;

    // Тесты механики склейки проверяют геометрию и стены при мягких минимумах, а не сами пороги: линия — прежние 2,5, пара — 2.
    internal PairMinScoreScope(double lineMin = 2.5, double pairMin = 2, double resultMin = -5)
    {
        DimensionThresholds.MergeLineMinScore = lineMin;
        DimensionThresholds.MergePairMinScore = pairMin;
        DimensionThresholds.MergeResultMinScore = resultMin;
    }

    // Минимумы склейки до 2026-10-26 (линия 2,5, пара 3,5): на них написаны тесты границ порогов.
    internal static PairMinScoreScope Legacy()
        => new(lineMin: 2.5, pairMin: 3.5, resultMin: 1.5);

    public void Dispose()
    {
        DimensionThresholds.MergePairMinScore = _saved;
        DimensionThresholds.MergeResultMinScore = _savedResult;
        DimensionThresholds.MergeLineMinScore = _savedLine;
    }
}
