using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineSnapshotsTests
{
    [Fact]
    public void DisabledDebugDoesNotAdvanceHistoryButHiddenSnapshotDoes()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Next());
        snapshots.Snap("hidden", [line], debugEnabled: true);
        snapshots.Snap("disabled", [line with { PerpOffset = Mm(100) }], debugEnabled: false);
        snapshots.Snap("next", [line]);

        DimLineSnapshots.Batch[] batches = snapshots.Drain(traces).ToArray();

        Assert.Equal(2, batches.Length);
        Assert.Equal("hidden", batches[0].Style);
        Assert.StartsWith(" + ", Assert.Single(batches[0].Lines).Change);
        Assert.Empty(Assert.Single(batches[1].Lines).Change);
    }

    [Fact]
    public void SmallDriftAccumulatesAcrossDrawsAgainstLastSignificantChange()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Next());
        snapshots.Snap("first", [line]);
        _ = snapshots.Drain(traces).ToArray();

        foreach (int offset in new[] { 1, 2, 3, 4, 6 })
        {
            snapshots.Snap("next", [line with { PerpOffset = Mm(offset) }]);
            string change = Assert.Single(Assert.Single(snapshots.Drain(traces)).Lines).Change;
            Assert.Equal(offset is 3 or 6 ? " Δperp=+3мм" : string.Empty, change);
        }

        Assert.Empty(snapshots.Drain(traces));
    }

    [Fact]
    public void NullKindPreservesItsPriorIdsAndEmptyKindDropsThem()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine room = Line(traces.Next());
        DimLine perimeter = Line(traces.Next());
        snapshots.Snap("both", [room], [perimeter]);
        snapshots.Snap("rooms", [], perimeter: null);
        snapshots.Snap("perimeter", rooms: null, perimeter: []);

        DimLineSnapshots.Batch[] batches = snapshots.Drain(traces).ToArray();

        Assert.Empty(batches[0].Dropped);
        Assert.Equal(new[] { room.TraceId }, batches[1].Dropped);
        Assert.Equal(new[] { perimeter.TraceId }, batches[2].Dropped);
    }

    [Fact]
    public void MergeAbsorbsRecordedAncestorsAndSkipsUnrecordedIntermediate()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine a = Line(traces.Next());
        DimLine b = Line(traces.Next());
        DimLine c = Line(traces.Next());
        int intermediate = traces.Next(a.TraceId, b.TraceId);
        DimLine merged = Line(traces.Next(intermediate, c.TraceId));
        snapshots.Snap("before", [a, b, c]);
        snapshots.Snap("merge", [merged]);

        DimLineSnapshots.Batch[] batches = snapshots.Drain(traces).ToArray();

        string change = Assert.Single(batches[1].Lines).Change;
        Assert.StartsWith(" #1+#2+#3→ ", change);
        Assert.Empty(batches[1].Dropped);
    }

    [Fact]
    public void MergeStopsAtNearestRecordedAncestorAcrossDraws()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        int a = traces.Next();
        int b = traces.Next();
        int c = traces.Next();
        DimLine intermediate = Line(traces.Next(a, b));
        snapshots.Snap("recorded", [intermediate, Line(c)]);
        _ = snapshots.Drain(traces).ToArray();
        DimLine merged = Line(traces.Next(intermediate.TraceId, c));
        snapshots.Snap("merged", [merged]);

        DimLineSnapshots.Batch batch = Assert.Single(snapshots.Drain(traces));

        Assert.StartsWith(" #3+#4→ ", Assert.Single(batch.Lines).Change);
        Assert.Empty(batch.Dropped);
    }

    [Fact]
    public void ResetClearsPendingSnapshotsAndComparisonHistory()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Next());
        snapshots.Snap("old", [line]);
        _ = snapshots.Drain(traces).ToArray();
        snapshots.Snap("pending", []);

        snapshots.Reset();
        snapshots.Snap("new", [line]);
        DimLineSnapshots.Batch batch = Assert.Single(snapshots.Drain(traces));

        Assert.Equal("new", batch.Style);
        Assert.StartsWith(" + ", Assert.Single(batch.Lines).Change);
        Assert.Empty(batch.Dropped);
    }

    [Fact]
    public void SnapCopiesInputAndOmitsUntracedLines()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Next());
        var lines = new List<DimLine> { line, Line(0) };
        snapshots.Snap("captured", lines);
        lines.Clear();

        DimLineSnapshots.Batch batch = Assert.Single(snapshots.Drain(traces));

        Assert.Same(line, Assert.Single(batch.Lines).Line);
    }

    [Fact]
    public void DeltaRetainsGeometryWeightDuplicateOpposeAndIdChanges()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Next()) with { OwnBoundaryElementIds = [new ElementId(10)] };
        snapshots.Snap("before", [line]);
        DimLine changed = line with
        {
            AlongMin = Mm(-3),
            AlongMax = Mm(1004),
            ShiftNormal = XYZ.BasisY.Negate(),
            Weight = BoundaryWeight.Auxiliary,
            DuplicateFaces = 2,
            DuplicateWith = [8, 9],
            Oppose = "loser:10<=winner:20",
            OwnBoundaryElementIds = [new ElementId(20)],
        };
        snapshots.Snap("after", [changed]);

        DimLineSnapshots.Batch[] batches = snapshots.Drain(traces).ToArray();
        string change = Assert.Single(batches[1].Lines).Change;

        Assert.Contains("Δalong=-3/+4мм", change);
        Assert.Contains(line.Weight + "→Auxiliary", change);
        Assert.Contains("dup=2 #8,#9", change);
        Assert.Contains("oppose=loser:10<=winner:20", change);
        Assert.Contains("Δnormal", change);
        Assert.Contains("Δids=+20:segment -10", change);
    }

    [Fact]
    public void OffsetReasonPrintsOnceNextToPerpDelta()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Next());
        DimLine shifted = line with { PerpOffset = Mm(300), OffsetWhy = "(база250+зазор50)" };
        snapshots.Snap("before", [line]);
        snapshots.Snap("offset", [shifted]);
        snapshots.Snap("after", [shifted]);

        DimLineSnapshots.Batch[] batches = snapshots.Drain(traces).ToArray();

        Assert.Equal(" Δperp=+300мм (база250+зазор50)", Assert.Single(batches[1].Lines).Change);
        Assert.Empty(Assert.Single(batches[2].Lines).Change);
    }

    private static DimLine Line(int trace)
        => new(XYZ.BasisX, XYZ.BasisY, 0, Mm(1000), 0, [])
        {
            TraceId = trace,
            Weight = BoundaryWeight.Brickwork,
        };

    private static double Mm(double value) => UnitManager.MmToFoot(value);
}

