using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ReferenceLedgerRulesTests
{

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void PerimeterOwnershipRequiresNearbyLines(double gapMm, bool gives)
    {
        ChainFact room = Chain(0, 0, 10, 1, BoundaryWeight.Auxiliary, 1000, 2000);
        ChainFact perimeter = Chain(1, gapMm, 10, 0, BoundaryWeight.Insulation, 0, 1000, 2000, 4000);

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([room, perimeter]);

        Assert.Equal(gives, owners[0][0] is not null);
        Assert.Equal(gives, owners[0][1] is not null);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void NeighbourLimitIncludesThreeMetres(double gap, bool gives)
    {
        ChainFact dense = Chain(0, 0, 1000, 2, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000);
        ChainFact sparse = Chain(1, gap, 10, 2, BoundaryWeight.Brickwork, -500, 1000, 2000, 4500);

        sparse = Better(sparse);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([dense, sparse]);

        Assert.Equal(gives, owners[0][1] is not null);
        Assert.Null(owners[1][1]);
    }

    [Fact]
    public void HigherLineScoreWinsRegardlessOfWeightAndTextWidth()
    {
        ChainFact insulation = Chain(0, -500, 10000, 1, BoundaryWeight.Insulation, 0, 1000, 2000, 4000);
        ChainFact brick = Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, -500, 1000, 2000, 4500);

        insulation = Better(insulation);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([insulation, brick]);

        Assert.Null(owners[0][1]);
        Assert.Equal(new LedgerOwner(0, 1), owners[1][1]);
    }

    [Fact]
    public void FullyCoveredLowerScoreGivesRegardlessOfWeight()
    {
        ChainFact end = Chain(0, -500, 10, 1, BoundaryWeight.RoomHole, 1000, 2000);
        ChainFact inner = Chain(1, 500, 10000, 1, BoundaryWeight.Auxiliary, 0, 1000, 2000, 4000);

        inner = Better(inner);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([end, inner]);

        Assert.Equal([new LedgerOwner(1, 1), new LedgerOwner(1, 2)], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(1, 1)]
    public void InsulationAndRoomCountDoNotProtectAWeakerRoomChain(int rooms, int otherRooms)
    {
        ChainFact first = Chain(0, -500, 10000, rooms, BoundaryWeight.Insulation, 1000, 2000);
        ChainFact second = Better(Chain(1, 500, 10, otherRooms, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000));
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);
        Assert.Equal(rooms == 0, owners[0][0] is null);
        Assert.Equal(rooms == 0, owners[1][1] is not null);
    }

    [Fact]
    public void SameEndpointOnBothChainsGoesByPriority()
    {
        ChainFact first = Chain(0, -500, 10000, 1, BoundaryWeight.Brickwork, 1000, 2000, 4000);
        ChainFact second = Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 1000, 2000, 4500);

        second = Better(second);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);

        Assert.Equal(new LedgerOwner(1, 0), owners[0][0]);
        Assert.Null(owners[1][0]);
    }

    [Fact]
    public void TwoPerimetersWithEqualLineScoreAndNormalRetainBoth()
    {
        ChainFact shortPerimeter = Chain(0, -500, 10000, 0, BoundaryWeight.Insulation, 1000, 2000);
        ChainFact longPerimeter = Chain(1, 500, 10, 0, BoundaryWeight.Insulation, 0, 1000, 2000, 4000);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([shortPerimeter, longPerimeter]);

        Assert.All(owners.SelectMany(static row => row), static owner => Assert.Null(owner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CrossingFaceOfRoomGoesToPerimeter(bool crossesBoth)
    {
        ChainFact first = Chain(0, -500, 10000, 1, BoundaryWeight.Auxiliary, 1000, 2000);
        ChainFact second = Chain(1, 500, 10, 0, BoundaryWeight.Insulation, 0, 1000, 2000, 4000);
        first = first with { Witnesses = [.. first.Witnesses.Select(w => w with { CrossesLine = true })] };
        second = second with { Witnesses = [.. second.Witnesses.Select(w => w with { CrossesLine = crossesBoth })] };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);

        // Второй — периметр (без помещений): общая грань уходит к нему, даже пересекающая только линию комнаты.
        Assert.Equal([new LedgerOwner(1, 1), new LedgerOwner(1, 2)], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Fact]
    public void GeometricCrossingBothLinesGoesToPerimeter()
    {
        ChainFact first = Chain(0, -500, 10000, 1, BoundaryWeight.Auxiliary, 0, 1000, 2000, 4000);
        ChainFact second = Chain(1, 500, 10, 0, BoundaryWeight.Insulation, -500, 1000, 2000, 4500);
        first = first with { Witnesses = [.. first.Witnesses.Select(w => w with { PerpMinMm = -1000, PerpMaxMm = 1000 })] };
        second = second with { Witnesses = [.. second.Witnesses.Select(w => w with { PerpMinMm = -1000, PerpMaxMm = 1000 })] };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);

        Assert.Equal([null, new LedgerOwner(1, 1), new LedgerOwner(1, 2), null], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Theory]
    [InlineData(false, true, true, false, 900, 2100)]
    [InlineData(false, true, true, true, 900, 4500)]
    [InlineData(true, true, true, false, -500, 2100)]
    [InlineData(true, false, true, true, -500, 4500)]
    [InlineData(false, false, true, false, 1900, 2100)]
    public void RemovedEndsTrimToRemainingFaceWithHundredMillimetreTail(bool a, bool b, bool c, bool d, double min, double max)
    {
        ChainFact chain = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000);

        var span = ReferenceLedger.FindRetainedExtent(chain, [a, b, c, d], -500, 4500);

        Assert.Equal((min, max), span!.Value);
    }

    [Theory]
    [InlineData(1000, 299, true)]
    [InlineData(1000, 300, false)]
    [InlineData(1000, 301, false)]
    [InlineData(299, 299, false)]
    public void OnlyShortenedLinesBelowThreeHundredMillimetresAreDropped(double originalMm, double retainedMm, bool dropped)
    {
        Assert.Equal(dropped, ReferenceLedger.IsShortenedBelowMinimum(
            RevitUtils.Helpers.UnitManager.MmToFoot(originalMm), RevitUtils.Helpers.UnitManager.MmToFoot(retainedMm)));
    }

    [Fact]
    public void EmptyRetainedMaskRemovesLine()
    {
        ChainFact chain = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 1000, 2000);

        Assert.Null(ReferenceLedger.FindRetainedExtent(chain, [false, false], 500, 2500));
    }

    [Fact]
    public void FarPerimeterDoesNotTakeRoomFaces()
    {
        ChainFact perimeter = Chain(0, -500, 10, 0, BoundaryWeight.Brickwork, 1000, 2000);
        ChainFact room = Chain(1, 5000, 10, 1, BoundaryWeight.Insulation, 0, 1000, 2000, 4000);
        room = room with { Witnesses = [.. room.Witnesses.Select(static w => w with { IsCorner = true })] };
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([perimeter, room]);

        Assert.All(owners.SelectMany(static row => row), static owner => Assert.Null(owner));
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 2, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 0)]
    public void ConflictingThreeNeighbourRulesKeepFacesInsteadOfCreatingOwnershipCycle(int a, int b, int c)
    {
        ChainFact inner = Chain(0, -500, 10, 1, BoundaryWeight.Auxiliary, 0, 1000, 2000, 4000);
        ChainFact priority = Chain(1, 500, 10, 2, BoundaryWeight.Insulation, -500, 1000, 2000, 4500);
        ChainFact protectedEnd = Chain(2, 1000, 10, 1, BoundaryWeight.Insulation, 1000, 2000);

        ChainFact[] chains = [inner, priority, protectedEnd];
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([chains[a], chains[b], chains[c]]);

        Assert.All(owners.SelectMany(static row => row), static owner => Assert.Null(owner));
    }

    [Fact]
    public void EqualCornerChainsKeepOnlyStrongerOne()
    {
        ChainFact crowded = Corners(Chain(0, -150, 10000, 1, BoundaryWeight.Brickwork, 1000, 1900));
        ChainFact roomy = Corners(Chain(1, 150, 10, 1, BoundaryWeight.Brickwork, 1000, 1900));

        roomy = Better(roomy);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([crowded, roomy]);

        Assert.Equal([new LedgerOwner(1, 0), new LedgerOwner(1, 1)], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Fact]
    public void CoveringNeighbourStopsGivingFacesToCoveredChain()
    {
        ChainFact covered = Chain(0, -500, 10, 1, BoundaryWeight.RoomHole, 1000, 2000, 3000);
        ChainFact cover = Chain(1, 500, 10, 1, BoundaryWeight.Auxiliary, 0, 1000, 2000, 3000, 4000);

        cover = Better(cover);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([covered, cover]);

        Assert.Equal([new LedgerOwner(1, 1), new LedgerOwner(1, 2), new LedgerOwner(1, 3)], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Fact]
    public void RoomEndFaceStaysWhenPerimeterDoesNotReachItsNextFace()
    {
        ChainFact room = Chain(0, 0, 10, 1, BoundaryWeight.Auxiliary, 0, 1000);
        ChainFact perimeter = Chain(1, 500, 10, 0, BoundaryWeight.Insulation, 990, 5000);

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([room, perimeter]);

        Assert.All(owners.SelectMany(static row => row), static owner => Assert.Null(owner));
    }

    [Fact]
    public void PerimeterGridGivesWayToRoomWallFace()
    {
        ChainFact room = Chain(0, 0, 10, 1, BoundaryWeight.Auxiliary, 0, 210, 1000);
        ChainFact perimeter = Chain(1, 500, 10, 0, BoundaryWeight.Insulation, -500, 200, 2000);
        perimeter = perimeter with { Witnesses = [perimeter.Witnesses[0], new WitnessFact(200, -3000, 3000, 50, WitnessHost.Grid) { CrossesLine = true }, perimeter.Witnesses[2]] };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([room, perimeter]);

        Assert.Null(owners[0][1]);
        Assert.Equal(new LedgerOwner(0, 1), owners[1][1]);
    }

    [Fact]
    public void KeeperEndIsCheckedAtItsOwnFace()
    {
        // Грань 225 сначала уходит защищённой K, у которой совпавшая грань 200 — край; затем O, где 230 внутренняя, забирает её у K.
        ChainFact chain = Chain(0, 0, 10000, 2, BoundaryWeight.Brickwork, 0, 225, 1000);
        ChainFact keeper = Chain(1, 500, 10, 1, BoundaryWeight.Insulation, 200, 2000);
        ChainFact other = Chain(2, -500, 10, 1, BoundaryWeight.Brickwork, -500, 230, 1500);

        other = Better(other);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([chain, keeper, other]);

        Assert.Equal(new LedgerOwner(2, 1), owners[0][1]);
    }

    [Theory]
    [InlineData(30, false)]
    [InlineData(30.0000000001, true)]
    [InlineData(30.001, true)]
    public void LedgerOwnershipRequiresMoreThanThirtyMillimetresOfOverlap(double overlapMm, bool gives)
    {
        ChainFact lower = Chain(0, 0, 10, 1, BoundaryWeight.Brickwork, 0, 10, 20, overlapMm) with
        {
            ReferenceElementIds = [1],
        };
        ChainFact higher = Better(Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 0, 10, 20, overlapMm)) with
        {
            ReferenceElementIds = [1],
        };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([lower, higher]);

        Assert.Equal(gives, owners[0].Any(static owner => owner is not null));
    }

    [Fact]
    public void SharedRoomAllowsLedgerOwnershipWithoutSharedElement()
    {
        ChainFact lower = Chain(0, 0, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000) with
        {
            ReferenceElementIds = [1],
            RoomIds = [100],
        };
        ChainFact higher = Better(Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000)) with
        {
            ReferenceElementIds = [2],
            RoomIds = [100],
        };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([lower, higher]);

        Assert.Equal(new LedgerOwner(1, 1), owners[0][1]);
    }

    [Fact]
    public void EnteredRoomAllowsLedgerOwnershipWithoutSharedElement()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            EnteredRooms = [new RoomRef(new ElementId(100), 0, XYZ.Zero)],
        };
        ChainFact lower = Chain(0, 0, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000) with
        {
            ReferenceElementIds = [1],
            RoomIds = ReferenceLedger.CollectRoomIds(line),
        };
        ChainFact higher = Better(Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000)) with
        {
            ReferenceElementIds = [2],
            RoomIds = [100],
        };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([lower, higher]);

        Assert.Equal(new LedgerOwner(1, 1), owners[0][1]);
    }

    [Fact]
    public void SharedHostAllowsLedgerOwnershipWithoutSharedRoom()
    {
        ChainFact lower = Chain(0, 0, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000) with
        {
            ReferenceElementIds = [1],
            RoomIds = [100],
        };
        ChainFact higher = Better(Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000)) with
        {
            ReferenceElementIds = [1],
            RoomIds = [200],
        };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([lower, higher]);

        Assert.Equal(new LedgerOwner(1, 1), owners[0][1]);
    }

    [Fact]
    public void UnrelatedChainsDoNotCompeteForDuplicateFaces()
    {
        ChainFact lower = Chain(0, 0, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000) with
        {
            ReferenceElementIds = [1],
            RoomIds = [100],
        };
        ChainFact higher = Better(Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000)) with
        {
            ReferenceElementIds = [2],
            RoomIds = [200],
        };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([lower, higher]);

        Assert.All(owners.SelectMany(static chain => chain), static owner => Assert.Null(owner));
    }

    [Fact]
    public void EqualCornersAreReportedAsATie()
    {
        ChainFact first = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000);
        ChainFact second = Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, -500, 1000, 2500);
        first = first with { Witnesses = [first.Witnesses[0], first.Witnesses[1] with { IsCorner = true }, first.Witnesses[2]] };
        second = second with { Witnesses = [second.Witnesses[0], second.Witnesses[1] with { IsCorner = true }, second.Witnesses[2]] };

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);

        Assert.Null(owners[0][1]);
        Assert.Null(owners[1][1]);
        Assert.True(DimensionAnalysis.AreNeighboringChains(first, second));
        Assert.NotNull(DimensionAnalysis.FindDuplicateWitnesses(first, second));
    }

    private static ChainFact Better(ChainFact chain) => chain with { Score = chain.Score!.Value with { TextMargin = 0.25 } };

    private static ChainFact Corners(ChainFact chain)
        => chain with { Witnesses = [.. chain.Witnesses.Select(static witness => witness with { IsCorner = true })] };

    private static ChainFact Chain(long id, double perp, double textWidth, int rooms, BoundaryWeight weight, params double[] positions)
        => new(id, rooms == 0, 1, 0, perp,
            [.. positions.Select(p => new WitnessFact(p, -100, 100, 10, WitnessHost.Along))],
            [new LabelFact(textWidth, 250, false)], 3000, string.Empty, 0,
            Score: DimLineScore.Calculate(3000, null, 0.5, DimensionReferenceDensity.MeasureSpacing(positions)))
        {
            RoomCount = rooms,
            Weight = weight,
        };
}
