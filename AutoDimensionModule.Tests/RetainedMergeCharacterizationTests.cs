using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

// Pins the journal and the result of the two retained merges (shared-face merge 12 and the final collinear merge) as they behaved before they shared one module.
[Collection("DimLineJournal")]
public sealed class RetainedMergeCharacterizationTests
{
    [Fact]
    public void SharedFaceMergeJournalsOnePairLineAndRecordsBothParents()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 100, 1500, 3500, ["B", "C"]);

        RunLines result = SharedFaceMergerTests.MergeAtFace(context, 1500, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.True(context.Scoring.TraceIds.TryGetParents(joined.TraceId, out int[] parents));
        Assert.Equal([first.TraceId, second.TraceId], parents);
        Assert.Equal(["12 DIM References #1+#2->#3 pair 5.32, line 4.31"], DimLineJournal.Lines);
    }

    [Fact]
    public void FinalCollinearMergeJoinsSharedFaceChainsAndJournalsOneLine()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 0, 1500, 3500, ["B", "C"]);

        RunLines result = FinalCollinearMerge.Run(context, RunLines.FromLines([first, second]), []);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.True(context.Scoring.TraceIds.TryGetParents(joined.TraceId, out int[] parents));
        Assert.Equal([first.TraceId, second.TraceId], parents);
        Assert.Equal(["13 DIM Placement #1+#2->#3 final collinear", "13 DIM Placement Final collinear: accepted 1; skipped "], DimLineJournal.Lines);
    }

    [Fact]
    public void FinalCollinearMergeKeepsBothLinesAndCountsAJoinRejection()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        // The faces at 1500 and 1510 mm are closer than FacePickMm, so the joined line is refused.
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 0, 1510, 3500, ["C", "D"]);

        RunLines result = FinalCollinearMerge.Run(context, RunLines.FromLines([first, second]), []);

        Assert.Equal(2, result.Rooms.Count);
        Assert.Equal(["13 DIM Placement Final collinear: accepted 0; skipped faces closer than FacePickMm 1"], DimLineJournal.Lines);
    }
}
