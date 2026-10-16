using AutoDimensionModule.Core;

namespace AutoDimensionModule.Tests;

// Порог пары на 2 ниже: t в сумму не входит, f при неизменном запасе — 0. Для тестов другого правила склейки, не счёта.
internal sealed class PairMinScoreScope : IDisposable
{
    private readonly double _saved = DimensionThresholds.MergePairMinScore;

    internal PairMinScoreScope() => DimensionThresholds.MergePairMinScore = _saved - 2;

    public void Dispose() => DimensionThresholds.MergePairMinScore = _saved;
}
