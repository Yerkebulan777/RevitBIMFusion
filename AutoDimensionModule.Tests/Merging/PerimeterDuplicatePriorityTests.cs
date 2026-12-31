using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.UnifiedDuplicateMergeTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class PerimeterDuplicatePriorityTests
{
    [Fact]
    public void PerimeterLineKeepsFacesAgainstHigherScoringRoomLine()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        DimLine perimeter = Chain(context, 1, 2000, [0, 1000, 1050], ["P0", "P1", "P2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            Rooms = [],
            IsPerimeter = true,
            CornerFaceReferences = ["P1", "P2"],
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine room = Chain(context, 2, 0, [0, 1000, 1050], ["R0", "R1", "R2"], [104, 102, 103], BoundaryWeight.Insulation) with
        {
            Rooms = [new RoomRef(new ElementId(500), 100)],
            IsPerimeter = false,
            CornerFaceReferences = ["R1", "R2"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([room], [perimeter]), _ => false);

        DimLine keptPerimeter = Assert.Single(result.Perimeter);
        Assert.Equal(["P0", "P1", "P2"], keptPerimeter.ReferenceKeys);
        DimLine trimmedRoom = Assert.Single(result.Rooms);
        Assert.Equal(["R0", "R1"], trimmedRoom.ReferenceKeys);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("perimeter", StringComparison.Ordinal));
    }

    [Fact]
    public void ShorterPerimeterLineIsNotDroppedByLongerRoomLine()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        DimLine perimeter = Chain(context, 1, 2000, [1000, 2000], ["P1", "P2"], [102, 103], BoundaryWeight.Brickwork) with
        {
            Rooms = [],
            IsPerimeter = true,
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine longerRoom = Chain(context, 2, 0, [0, 1000, 2000, 3000], ["A", "B", "C", "D"], [101, 102, 103, 104], BoundaryWeight.Insulation) with
        {
            Rooms = [new RoomRef(new ElementId(500), 100)],
            IsPerimeter = false,
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([longerRoom], [perimeter]), _ => false);

        DimLine keptPerimeter = Assert.Single(result.Perimeter);
        Assert.Equal(["P1", "P2"], keptPerimeter.ReferenceKeys);
    }

    [Fact]
    public void TwoPerimeterLinesResolveDuplicatesByScore()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        DimLine strong = Chain(context, 1, 0, [0, 1000, 1050], ["S0", "S1", "S2"], [101, 102, 103], BoundaryWeight.Insulation) with
        {
            Rooms = [],
            IsPerimeter = true,
            CornerFaceReferences = ["S1", "S2"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine weak = Chain(context, 2, 2000, [0, 1000, 1050], ["W0", "W1", "W2"], [104, 102, 103], BoundaryWeight.Brickwork) with
        {
            Rooms = [],
            IsPerimeter = true,
            CornerFaceReferences = ["W1", "W2"],
            Score = new DimLineScore(-1, -1, 50),
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([], [weak, strong]), _ => false);

        Assert.Equal(2, result.Perimeter.Count);
        DimLine keptStrong = Assert.Single(result.Perimeter, line => line.TraceId == strong.TraceId);
        Assert.Equal(["S0", "S1", "S2"], keptStrong.ReferenceKeys);
        DimLine trimmedWeak = Assert.Single(result.Perimeter, line => line.TraceId == weak.TraceId);
        Assert.Equal(["W0", "W1"], trimmedWeak.ReferenceKeys);
    }

    [Fact]
    public void MergedPerimeterLineOutsideRoomDropsRoomAndKeepsPerimeterPriority()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        RoomRef roomA = new(new ElementId(5211353), 100);
        context.Scoring.RoomOutlines[ElementIdHelper.GetRaw(roomA.Id)] = new RoomOutline(roomA,
        [
            new XYZ(Mm(0), Mm(-2000), 0),
            new XYZ(Mm(5000), Mm(-2000), 0),
            new XYZ(Mm(5000), Mm(0), 0),
            new XYZ(Mm(0), Mm(0), 0),
        ]);

        DimLine outerPerimeter = Line(1, 1000, length: 5000) with { Rooms = [], IsPerimeter = true };
        DimLine innerRoom = Line(2, -500, length: 3000) with { Rooms = [roomA], IsPerimeter = false };
        MergeFrame pair = MergeFrame.Create(outerPerimeter, innerRoom);
        DimLine merged = RoomMergePair.BuildPlanLine(pair, outerPerimeter.Span, [], roomOutlines: context.Scoring.RoomOutlines);
        Assert.True(merged.IsPerimeter);
        Assert.Empty(merged.Rooms);

        DimLine mergedWithFaces = Chain(context, 666, 1000, [0, 4000, 4900, 4950], ["M0", "M1", "M2", "M3"], [201, 202, 203, 204], BoundaryWeight.Insulation) with
        {
            Rooms = merged.Rooms,
            IsPerimeter = merged.IsPerimeter,
            CornerFaceReferences = ["M2", "M3"],
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine competingRoom = Chain(context, 665, -200, [4000, 4900, 4950], ["C1", "C2", "C3"], [202, 203, 204], BoundaryWeight.Insulation) with
        {
            Rooms = [roomA],
            IsPerimeter = false,
            CornerFaceReferences = ["C2", "C3"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, RunLines.FromLines([mergedWithFaces, competingRoom]), _ => false);

        DimLine keptPerimeter = Assert.Single(result.Perimeter);
        Assert.Equal(666, keptPerimeter.TraceId);
        Assert.Equal(["M0", "M1", "M2", "M3"], keptPerimeter.ReferenceKeys);
    }

    [Fact]
    public void PerimeterLineCarryingRoomStillKeepsPriorityOverRoomLine()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        RoomRef roomA = new(new ElementId(500), 100);
        DimLine perimeter = Chain(context, 1, 2000, [0, 1000, 1050], ["P0", "P1", "P2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            Rooms = [roomA],
            IsPerimeter = true,
            CornerFaceReferences = ["P1", "P2"],
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine room = Chain(context, 2, 0, [0, 1000, 1050], ["R0", "R1", "R2"], [104, 102, 103], BoundaryWeight.Insulation) with
        {
            Rooms = [roomA],
            IsPerimeter = false,
            CornerFaceReferences = ["R1", "R2"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, RunLines.FromLines([room, perimeter]), _ => false);

        DimLine keptPerimeter = Assert.Single(result.Perimeter);
        Assert.Equal(["P0", "P1", "P2"], keptPerimeter.ReferenceKeys);
        DimLine trimmedRoom = Assert.Single(result.Rooms);
        Assert.Equal(["R0", "R1"], trimmedRoom.ReferenceKeys);
    }

    [Fact]
    public void NonPerimeterLineWithoutRoomsDoesNotGetPerimeterPriority()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        DimLine roomlessNonPerimeter = Chain(context, 1, 2000, [0, 1000, 1050], ["N0", "N1", "N2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            Rooms = [],
            IsPerimeter = false,
            CornerFaceReferences = ["N1", "N2"],
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine strongRoom = Chain(context, 2, 0, [0, 1000, 1050], ["R0", "R1", "R2"], [104, 102, 103], BoundaryWeight.Insulation) with
        {
            Rooms = [new RoomRef(new ElementId(500), 100)],
            IsPerimeter = false,
            CornerFaceReferences = ["R1", "R2"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, RunLines.FromLines([roomlessNonPerimeter, strongRoom]), _ => false);

        Assert.Empty(result.Perimeter);
        Assert.Equal(2, result.Rooms.Count);
        DimLine keptStrong = Assert.Single(result.Rooms, line => line.TraceId == strongRoom.TraceId);
        Assert.Equal(["R0", "R1", "R2"], keptStrong.ReferenceKeys);
        DimLine trimmedWeak = Assert.Single(result.Rooms, line => line.TraceId == roomlessNonPerimeter.TraceId);
        Assert.Equal(["N0", "N1"], trimmedWeak.ReferenceKeys);
    }
}
