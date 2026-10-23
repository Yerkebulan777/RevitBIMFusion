using AutoDimensionModule.Core;

namespace AutoDimensionModule.Tests;

internal sealed class PairMinScoreScope : IDisposable
{
    private readonly double _saved = DimensionThresholds.MergePairMinScore;

    private readonly double _savedResult = DimensionThresholds.MergeResultMinScore;
    private readonly double _savedTotal = DimensionThresholds.MergeMinScore;
    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;

    internal PairMinScoreScope()
    {
        DimensionThresholds.MergePairMinScore = 2;
        DimensionThresholds.MergeResultMinScore = -5;
        DimensionThresholds.MergeMinScore = 0;
    }

    public void Dispose()
    {
        DimensionThresholds.MergePairMinScore = _saved;
        DimensionThresholds.MergeResultMinScore = _savedResult;
        DimensionThresholds.MergeMinScore = _savedTotal;
        DimensionThresholds.MergeLineMinScore = _savedLine;
    }
}
