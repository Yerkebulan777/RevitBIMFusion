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
        var placement = new ReferenceLedger.Placement([shortPerimeter, longPerimeter]);

        Assert.All(placement.Owners.SelectMany(static row => row), static owner => Assert.Null(owner));
        Assert.All(placement.DescribeKeptDuplicates(), static kept => Assert.Equal((KeepReason.Stronger, KeepReason.Stronger), (kept.Own, kept.Neighbor)));
        placement.ConfirmAcceptedReferences(1, [true, true, true, true]);
        Assert.Equal([true, true], placement.GetRetainedReferences(0));
        placement.ConfirmAcceptedReferences(0, [true, true]);
        Assert.Equal([true, true, true, true], placement.GetRetainedReferences(1));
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

    [Fact]
    public void NoRemainingFaceRemovesLineAfterOwnerConfirmation()
    {
        ChainFact donor = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 1000, 2000);
        ChainFact owner = Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000);
        owner = Better(owner);
        var placement = new ReferenceLedger.Placement([donor, owner]);

        Assert.Equal([1, 0], placement.Order);
        Assert.NotNull(ReferenceLedger.FindRetainedExtent(donor, placement.GetRetainedReferences(0), 500, 2500));
        placement.ConfirmAcceptedReferences(1, [true, true, true, true]);

        Assert.Null(ReferenceLedger.FindRetainedExtent(donor, placement.GetRetainedReferences(0), 500, 2500));
    }

    [Fact]
    public void FarPerimeterDoesNotTakeRoomFaces()
    {
        ChainFact perimeter = Chain(0, -500, 10, 0, BoundaryWeight.Brickwork, 1000, 2000);
        ChainFact room = Chain(1, 5000, 10, 1, BoundaryWeight.Insulation, 0, 1000, 2000, 4000);
        room = room with { Witnesses = [.. room.Witnesses.Select(static w => w with { IsCorner = true })] };
        var placement = new ReferenceLedger.Placement([perimeter, room]);

        Assert.Equal([0, 1], placement.Order);
        Assert.Equal([true, true], placement.GetRetainedReferences(0));
        placement.ConfirmAcceptedReferences(0, [true, true]);
        Assert.Equal([true, true, true, true], placement.GetRetainedReferences(1));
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
    public void ChainCoveredByNeighbourGivesAllFacesIncludingCornersAndIsDropped()
    {
        ChainFact small = Corners(Chain(0, -150, 10, 1, BoundaryWeight.Brickwork, 1000, 2000));
        ChainFact large = Corners(Chain(1, 150, 10000, 1, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000));
        large = Better(large);
        var placement = new ReferenceLedger.Placement([small, large]);

        Assert.Equal([new LedgerOwner(1, 1), new LedgerOwner(1, 2)], placement.Owners[0]);
        Assert.All(placement.Owners[1], static owner => Assert.Null(owner));
        Assert.Equal([1, 0], placement.Order);
        placement.ConfirmAcceptedReferences(1, [true, true, true, true]);
        Assert.Null(ReferenceLedger.FindRetainedExtent(small, placement.GetRetainedReferences(0), 500, 2500));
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
    public void CoverNotesNameRuleThatKeepsNestedChain()
    {
        ChainFact small = Chain(0, -150, 10, 1, BoundaryWeight.Brickwork, 1000, 2000);
        ChainFact large = Chain(1, 150, 10000, 1, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000);
        large = Better(large);
        ChainFact through = small with { Witnesses = [.. small.Witnesses.Select(static witness => witness with { PerpMinMm = -1000, PerpMaxMm = 1000 })] };
        ChainFact far = small with { PerpMm = 5000 };
        ChainFact crossing = small with { Witnesses = [.. small.Witnesses.Select(static witness => witness with { CrossesLine = true })] };

        Assert.Equal([(0, 1, "covered")], ReferenceLedger.DescribeChainCoverage([small, large]));
        Assert.Equal([(0, 1, "covered")], ReferenceLedger.DescribeChainCoverage([through, large]));
        Assert.Equal([(0, 1, "covered")], ReferenceLedger.DescribeChainCoverage([crossing, large]));
        Assert.Equal([(0, 1, "not a neighbor: across 4850 mm")], ReferenceLedger.DescribeChainCoverage([far, large]));
        ChainFact shifted = small with { Witnesses = [small.Witnesses[0] with { AlongMm = 1200 }, small.Witnesses[1]] };
        Assert.Equal([(0, 1, "face 10@1200 at neighbor shifted along by -200 mm, across 300 mm; own: line -150, face across -100..100; neighbor: line 150, face across -100..100")], ReferenceLedger.DescribeChainCoverage([shifted, large]));
        Assert.Equal([(0, 1, "face 10@1200 at neighbor shifted along by -200 mm, across 4850 mm, not a neighbor; own: line 5000, face across -100..100; neighbor: line 150, face across -100..100")], ReferenceLedger.DescribeChainCoverage([shifted with { PerpMm = 5000 }, large]));
    }

    [Fact]
    public void GridOnlyChainIsDroppedOnlyWhenItsGridPairIsMeasuredElsewhere()
    {
        ChainFact gridOnly = Chain(0, -150, 10, 1, BoundaryWeight.Brickwork, 0, 3000) with
        {
            Witnesses = [new WitnessFact(0, -100, 100, 100, WitnessHost.Grid), new WitnessFact(3000, -100, 100, 200, WitnessHost.Grid)],
        };
        ChainFact measured = Chain(1, 5000, 10, 1, BoundaryWeight.Brickwork, 0, 1500, 3000) with
        {
            Witnesses = [new WitnessFact(0, 4900, 5100, 100, WitnessHost.Grid), new WitnessFact(1500, 4900, 5100, 10, WitnessHost.Along), new WitnessFact(3000, 4900, 5100, 200, WitnessHost.Grid)],
        };

        var dropped = new ReferenceLedger.Placement([gridOnly, measured]);
        Assert.Equal([false, false], dropped.GetRetainedReferences(0, out bool isDropped));
        Assert.True(isDropped);
        Assert.Equal([false, false], dropped.GetExpectedReferences(0));
        Assert.Equal([true, true, true], dropped.GetRetainedReferences(1));

        var alone = new ReferenceLedger.Placement([gridOnly]);
        Assert.Equal([true, true], alone.GetRetainedReferences(0, out bool isAloneDropped));
        Assert.False(isAloneDropped);
    }

    [Fact]
    public void RoomEndFaceStaysWhenPerimeterDoesNotReachItsNextFace()
    {
        ChainFact room = Chain(0, 0, 10, 1, BoundaryWeight.Auxiliary, 0, 1000);
        ChainFact perimeter = Chain(1, 500, 10, 0, BoundaryWeight.Insulation, 990, 5000);

        var placement = new ReferenceLedger.Placement([room, perimeter]);

        Assert.All(placement.Owners.SelectMany(static row => row), static owner => Assert.Null(owner));
        Assert.Equal([new KeptDuplicate(0, 1, 1, KeepReason.EndNotCovered, KeepReason.EndNotCovered)], placement.DescribeKeptDuplicates());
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

    [Fact]
    public void EqualCornersAreReportedAsATie()
    {
        ChainFact first = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000);
        ChainFact second = Chain(1, 500, 10, 1, BoundaryWeight.Brickwork, -500, 1000, 2500);
        first = first with { Witnesses = [first.Witnesses[0], first.Witnesses[1] with { IsCorner = true }, first.Witnesses[2]] };
        second = second with { Witnesses = [second.Witnesses[0], second.Witnesses[1] with { IsCorner = true }, second.Witnesses[2]] };

        var placement = new ReferenceLedger.Placement([first, second]);

        Assert.Equal([new KeptDuplicate(0, 1, 1, KeepReason.Stronger, KeepReason.Stronger)], placement.DescribeKeptDuplicates());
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
