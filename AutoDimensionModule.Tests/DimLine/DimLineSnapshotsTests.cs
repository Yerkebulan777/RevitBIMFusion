using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineSnapshotsTests
{
    [Fact]
    public void DisabledDebugDoesNotAdvanceHistoryButHiddenSnapshotDoes()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate());
        snapshots.Capture("hidden", [line], debugEnabled: true);
        snapshots.Capture("disabled", [line with { PerpOffset = Mm(100) }], debugEnabled: false);
        snapshots.Capture("next", [line]);

        DimLineSnapshots.Batch[] batches = snapshots.WritePendingSnapshots(traces).ToArray();

        Assert.Equal(2, batches.Length);
        Assert.Equal("hidden", batches[0].Style);
        Assert.StartsWith(" + ", Assert.Single(batches[0].Lines).Change);
        Assert.Empty(Assert.Single(batches[1].Lines).Change);
    }

    [Fact]
    public void FirstSnapshotPrintsOffsetReason()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        snapshots.Capture("rooms", [Line(traces.Allocate()) with { OffsetWhy = "(base250+gap50)" }]);

        DimLineSnapshots.Batch batch = Assert.Single(snapshots.WritePendingSnapshots(traces).ToArray());

        Assert.Equal(" + Brickwork 1000 mm (base250+gap50)", Assert.Single(batch.Lines).Change);
    }

    [Fact]
    public void SmallDriftAccumulatesAcrossDrawsAgainstLastSignificantChange()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate());
        snapshots.Capture("first", [line]);
        _ = snapshots.WritePendingSnapshots(traces).ToArray();

        foreach (int offset in new[] { 1, 2, 3, 4, 6 })
        {
            snapshots.Capture("next", [line with { PerpOffset = Mm(offset) }]);
            string change = Assert.Single(Assert.Single(snapshots.WritePendingSnapshots(traces)).Lines).Change;
            Assert.Equal(offset is 3 or 6 ? " Δperp=+3 mm" : string.Empty, change);
        }

        Assert.Empty(snapshots.WritePendingSnapshots(traces));
    }

    [Fact]
    public void NullKindPreservesItsPriorIdsAndEmptyKindDropsThem()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine room = Line(traces.Allocate());
        DimLine perimeter = Line(traces.Allocate());
        snapshots.Capture("both", [room], [perimeter]);
        snapshots.Capture("rooms", [], perimeter: null);
        snapshots.Capture("perimeter", rooms: null, perimeter: []);

        DimLineSnapshots.Batch[] batches = snapshots.WritePendingSnapshots(traces).ToArray();

        Assert.Empty(batches[0].Dropped);
        Assert.Equal(new[] { room.TraceId }, batches[1].Dropped);
        Assert.Equal(new[] { perimeter.TraceId }, batches[2].Dropped);
    }

    [Fact]
    public void MergeAbsorbsRecordedAncestorsAndSkipsUnrecordedIntermediate()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine a = Line(traces.Allocate());
        DimLine b = Line(traces.Allocate());
        DimLine c = Line(traces.Allocate());
        int intermediate = traces.Allocate(a.TraceId, b.TraceId);
        DimLine merged = Line(traces.Allocate(intermediate, c.TraceId));
        snapshots.Capture("before", [a, b, c]);
        snapshots.Capture("merge", [merged]);

        DimLineSnapshots.Batch[] batches = snapshots.WritePendingSnapshots(traces).ToArray();

        string change = Assert.Single(batches[1].Lines).Change;
        Assert.StartsWith(" #1+#2+#3→ ", change);
        Assert.Empty(batches[1].Dropped);
    }

    [Fact]
    public void MergeStopsAtNearestRecordedAncestorAcrossDraws()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        int a = traces.Allocate();
        int b = traces.Allocate();
        int c = traces.Allocate();
        DimLine intermediate = Line(traces.Allocate(a, b));
        snapshots.Capture("recorded", [intermediate, Line(c)]);
        _ = snapshots.WritePendingSnapshots(traces).ToArray();
        DimLine merged = Line(traces.Allocate(intermediate.TraceId, c));
        snapshots.Capture("merged", [merged]);

        DimLineSnapshots.Batch batch = Assert.Single(snapshots.WritePendingSnapshots(traces));

        Assert.StartsWith(" #3+#4→ ", Assert.Single(batch.Lines).Change);
        Assert.Empty(batch.Dropped);
    }

    [Fact]
    public void ResetClearsPendingSnapshotsAndComparisonHistory()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate());
        snapshots.Capture("old", [line]);
        _ = snapshots.WritePendingSnapshots(traces).ToArray();
        snapshots.Capture("pending", []);

        snapshots.Reset();
        snapshots.Capture("new", [line]);
        DimLineSnapshots.Batch batch = Assert.Single(snapshots.WritePendingSnapshots(traces));

        Assert.Equal("new", batch.Style);
        Assert.StartsWith(" + ", Assert.Single(batch.Lines).Change);
        Assert.Empty(batch.Dropped);
    }

    [Fact]
    public void SnapCopiesInputAndOmitsUntracedLines()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate());
        var lines = new List<DimLine> { line, Line(0) };
        snapshots.Capture("captured", lines);
        lines.Clear();

        DimLineSnapshots.Batch batch = Assert.Single(snapshots.WritePendingSnapshots(traces));

        Assert.Same(line, Assert.Single(batch.Lines).Line);
    }

    [Fact]
    public void DeltaRetainsGeometryWeightDuplicateOpposeAndIdChanges()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate()) with { OwnBoundaryElementIds = [new ElementId(10)] };
        snapshots.Capture("before", [line]);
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
        snapshots.Capture("after", [changed]);

        DimLineSnapshots.Batch[] batches = snapshots.WritePendingSnapshots(traces).ToArray();
        string change = Assert.Single(batches[1].Lines).Change;

        Assert.Contains("Δalong=-3/+4 mm", change);
        Assert.Contains(line.Weight + "→Auxiliary", change);
        Assert.Contains("dup=2 #8,#9", change);
        Assert.Contains("oppose=loser:10<=winner:20", change);
        Assert.Contains("Δnormal", change);
        Assert.Contains("Δids=+20:segment -10", change);
    }

    [Fact]
    public void ReversedNormalReportsPhysicalOffsetChange()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate()) with { PerpOffset = Mm(900) };
        snapshots.Capture("before", [line]);
        snapshots.Capture("after", [line with { ShiftNormal = XYZ.BasisY.Negate(), PerpOffset = Mm(-650) }]);

        string change = Assert.Single(snapshots.WritePendingSnapshots(traces).Last().Lines).Change;

        Assert.Equal(" Δperp=-250 mm Δnormal", change);
    }

    [Fact]
    public void OffsetReasonPrintsOnceNextToPerpDelta()
    {
        var snapshots = new DimLineSnapshots();
        var traces = new TraceIds();
        DimLine line = Line(traces.Allocate());
        DimLine shifted = line with { PerpOffset = Mm(300), OffsetWhy = "(base250+gap50)" };
        snapshots.Capture("before", [line]);
        snapshots.Capture("offset", [shifted]);
        snapshots.Capture("after", [shifted]);

        DimLineSnapshots.Batch[] batches = snapshots.WritePendingSnapshots(traces).ToArray();

        Assert.Equal(" Δperp=+300 mm (base250+gap50)", Assert.Single(batches[1].Lines).Change);
        Assert.Empty(Assert.Single(batches[2].Lines).Change);
    }

    private static DimLine Line(int trace)
        => new(XYZ.BasisX, XYZ.BasisY, 0, Mm(1000), 0, [])
        {
            TraceId = trace,
            Weight = BoundaryWeight.Brickwork,
        };
}

