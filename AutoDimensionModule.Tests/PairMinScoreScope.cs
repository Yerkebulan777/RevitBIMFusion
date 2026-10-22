using AutoDimensionModule.Core;

namespace AutoDimensionModule.Tests;

internal sealed class PairMinScoreScope : IDisposable
{
    private readonly double _saved = DimensionThresholds.MergePairMinScore;

    private readonly double _savedResult = DimensionThresholds.MergeResultMinScore;
    private readonly double _savedTotal = DimensionThresholds.MergeMinScore;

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
    }
}
