using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RetainedPlanQualityCacheTests
{
    [Fact]
    public void IdenticalCompletePieceSetReusesActualGlobalMetrics()
    {
        var cache = new RetainedPlanQualityCache();
        ReferenceLedger.LedgerPiece[] pieces = [new(0, [0, 1]), new(1, [2, 3])];
        int full = 0;
        var measured = new PlanKey(2, 3, 4, 5, M: 6, D: -1);
        Assert.Equal(measured, cache.Evaluate(pieces, Measure));
        Assert.Equal(measured, cache.Evaluate([new(0, [0, 1]), new(1, [2, 3])], Measure));
        Assert.Equal(1, full);
        Assert.Equal(1, cache.Reused);

        PlanKey? Measure() { full++; return measured; }
    }

    [Fact]
    public void ReferenceChangesAndCreationOrderCannotReuseAnotherPlan()
    {
        var cache = new RetainedPlanQualityCache();
        ReferenceLedger.LedgerPiece[] first = [new(0, [0, 1]), new(1, [2, 3])];
        ReferenceLedger.LedgerPiece[] different = [new(0, [0, 2]), new(1, [2, 3])];
        ReferenceLedger.LedgerPiece[] reversed = [new(1, [2, 3]), new(0, [0, 1])];
        int full = 0;
        Assert.Equal(1, cache.Evaluate(first, Measure)!.Value.C);
        Assert.Equal(2, cache.Evaluate(different, Measure)!.Value.C);
        Assert.Equal(3, cache.Evaluate(reversed, Measure)!.Value.C);
        Assert.Equal(1, cache.Evaluate(first, Measure)!.Value.C);
        Assert.Equal(3, cache.Full);
        Assert.Equal(1, cache.Reused);

        PlanKey? Measure() => new(0, ++full, 4, 0);
    }

    [Fact]
    public void UnknownQualityStaysUnknownAndDoesNotBecomeAnInventedScore()
    {
        var cache = new RetainedPlanQualityCache();
        ReferenceLedger.LedgerPiece[] pieces = [new(0, [0, 1])];
        Assert.Null(cache.Evaluate(pieces, () => null));
        Assert.Null(cache.Evaluate(pieces, () => throw new InvalidOperationException("Already evaluated.")));
        Assert.Equal(1, cache.Full);
        Assert.Equal(1, cache.Reused);
    }
}
