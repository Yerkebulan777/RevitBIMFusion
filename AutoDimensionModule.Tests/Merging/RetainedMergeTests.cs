using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class RetainedMergeTests
{
    [Fact]
    public void CommitRecordsBothParentsKeepsBothRemovedKeysAndJournalsOnce()
    {
        const int leftIndex = 0;
        const int rightIndex = 1;
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]) with { RemovedReferenceKeys = ["X"] };
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 0, 1500, 3500, ["B", "C"]) with { RemovedReferenceKeys = ["Y", "X"] };
        DimLine other = SharedFaceMergerTests.Chain(context, 13, 500, 0, 600, ["D", "E"]);
        List<DimLine> lines = [first, second, other];

        DimLine joined = RetainedMerge.Commit(context, lines, leftIndex, rightIndex, first, "section", merged => "merged #" + merged.TraceId);

        Assert.Equal(2, lines.Count);
        Assert.Same(other, lines[0]);
        Assert.Same(joined, lines[1]);
        Assert.Equal(["X", "Y"], joined.RemovedReferenceKeys);
        Assert.True(context.Scoring.TraceIds.TryGetParents(joined.TraceId, out int[] parents));
        Assert.Equal([first.TraceId, second.TraceId], parents);
        Assert.Equal(["section merged #" + joined.TraceId], DimLineJournal.Lines);
    }

    [Fact]
    public void FinalCollinearMergeKeepsTheRemovedKeysOfBothParents()
    {
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]) with { RemovedReferenceKeys = ["X"] };
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 0, 1500, 3500, ["B", "C"]) with { RemovedReferenceKeys = ["Y"] };

        RunLines result = FinalCollinearMerge.Run(context, RunLines.FromLines([first, second]), []);

        Assert.Equal(["X", "Y"], Assert.Single(result.Rooms).RemovedReferenceKeys);
    }
}
