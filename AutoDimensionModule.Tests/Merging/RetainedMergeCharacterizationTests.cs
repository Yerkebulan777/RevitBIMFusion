using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using Xunit;

namespace AutoDimensionModule.Tests;

// Pins the journal and the result of the two retained merges (shared-face merge 12 and the final collinear merge) as they behaved before they shared one module.
[Collection("DimLineJournal")]
public sealed class RetainedMergeCharacterizationTests
{
    [Theory]
    [InlineData(0, 0, "B")]
    [InlineData(30, 0, "B")]
    [InlineData(50, 0, "B")]
    [InlineData(50, 100, "A")]
    [InlineData(51, 0, null)]
    public void TrialAxisSelectsClosestFaceRegardlessOfRank(double gap, double axis, string? expected)
    {
        var corner = new WitnessFact(1000, 90, 110, 1, WitnessHost.Crossing)
            { ReferenceKey = "A", IsCorner = true, Weight = BoundaryWeight.Brickwork };
        var other = new WitnessFact(1000 + gap, -200, 5, 2, WitnessHost.Along)
            { ReferenceKey = "B", Weight = BoundaryWeight.Auxiliary };
        var trial = new ChainFact(0, false, 1, 0, axis, [corner, other], 0);
        var selection = new MergeFaceSelection();
        selection.Select(trial, trial with { Witnesses = [corner] }, trial with { Witnesses = [other] });

        Assert.Equal(expected is null || expected == "A", selection.Keeps("A"));
        Assert.Equal(expected is null || expected == "B", selection.Keeps("B"));
    }

    [Fact]
    public void FaceSelectionKeepsBothSidesOfThinWallAndShortParentSegments()
    {
        var a = new WitnessFact(1000, 0, 20, 1, WitnessHost.Crossing) { ReferenceKey = "A", ThicknessMm = 40 };
        var b = a with { AlongMm = 1040, ReferenceKey = "B" };
        var trial = new ChainFact(0, false, 1, 0, 0, [a, b], 0);
        Assert.False(new MergeFaceSelection().Select(trial, trial with { Witnesses = [a] }, trial with { Witnesses = [b] }));

        var c = b with { HostId = 2, ReferenceKey = "C" };
        var parent = trial with { Witnesses = [a, c] };
        Assert.False(new MergeFaceSelection().Select(parent, parent, trial with { Witnesses = [] }));
    }

    [Fact]
    public void FaceSelectionRetainsAdjacentMeasurementsWithDifferentCoincidentHosts()
    {
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLineJournal.Lines.Clear();
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 100, 1550, 3500, ["C", "D"]);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        Assert.Equal(["A", "B", "D"], Assert.Single(result.Rooms).ReferenceKeys);
        Assert.Contains(DimLineJournal.Lines, row => row.Contains("nearest to axis: keep 66@1500") && row.Contains("over 67@1550"));
    }

    [Fact]
    public void SharedFaceMergeJournalsOnePairLineAndRecordsBothParents()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = SharedFaceMergerTests.CreateContext([]);
        DimLine first = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = SharedFaceMergerTests.Chain(context, 12, 100, 1500, 3500, ["B", "C"]);

        RunLines result = SharedFaceMergerTests.MergeLines(context, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.True(context.Scoring.TraceIds.TryGetParents(joined.TraceId, out int[] parents));
        Assert.Equal([first.TraceId, second.TraceId], parents);
        Assert.Equal(["08 DIM References #1+#2->#3 pair 0.55, line 0.48"], DimLineJournal.Lines);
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
        Assert.Equal(["09 DIM Placement #1+#2->#3 final collinear", "09 DIM Placement Final collinear: accepted 1; skipped "], DimLineJournal.Lines);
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
        Assert.Equal(["09 DIM Placement Final collinear: accepted 0; skipped faces closer than FacePickMm 1"], DimLineJournal.Lines);
    }
}
