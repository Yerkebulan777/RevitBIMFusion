using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ReferenceLedgerTests
{
    private const long CommonWall = 10;

    [Fact]
    public void CrowdedCorridorGivesOpeningToRoomWithFreeText()
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([corridor, room]);

        Assert.Equal([null, new LedgerOwner(1, 1), new LedgerOwner(1, 2), null], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Fact]
    public void EndFaceUsesInternalBonusWhileEqualInternalFacesStay()
    {
        ChainFact sparse = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(1000), Jamb(2000), Cross(4000, -3000, -100, 2));
        ChainFact dense = Horizontal(1, 500, Jamb(1000), Jamb(2000), Cross(2300, 100, 3000, 3));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([sparse, dense]);

        Assert.All(owners[0], static owner => Assert.Null(owner));
        Assert.Equal([new LedgerOwner(0, 1), null, null], owners[1]);
    }

    [Fact]
    public void EqualCrossingScoresRetainBothFaces()
    {
        ChainFact first = Horizontal(0, -500, Cross(-500, -3000, -100, 5), Cross(1000, -3000, 3000, 1), Cross(2000, -3000, -100, 6));
        ChainFact second = Horizontal(1, 500, Cross(-800, 100, 3000, 7), Cross(1000, -3000, 3000, 1), Cross(2500, 100, 3000, 8));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);

        Assert.All(owners.SelectMany(static chain => chain), static owner => Assert.Null(owner));
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(30, false)]
    public void FaceOfOtherElementCloserThanThirtyMillimetresIsDuplicate(double shiftMm, bool gives)
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Cross(200 + shiftMm, 100, 3000, 9), Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([corridor, room]);

        Assert.Equal(gives, owners[0][1] == new LedgerOwner(1, 1));
        Assert.Equal(new LedgerOwner(1, 2), owners[0][2]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GridGivesWayToWallFace(bool gridInDenseChain)
    {
        WitnessFact grid = new(200, -3000, 3000, 50, WitnessHost.Grid) { CrossesLine = true };
        WitnessFact wall = Jamb(210);
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), gridInDenseChain ? grid : wall, Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), gridInDenseChain ? wall : grid, Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([corridor, room]);

        Assert.Equal(gridInDenseChain ? new LedgerOwner(1, 1) : null, owners[0][1]);
        Assert.Equal(gridInDenseChain ? null : new LedgerOwner(0, 1), owners[1][1]);
    }

    [Fact]
    public void StaggeredEndFacesStayWhenNeighbourDoesNotReachNextFace()
    {
        ChainFact left = Horizontal(0, -500, Cross(0, -3000, -100, 1), Cross(1000, -3000, -100, 2));
        ChainFact right = Horizontal(1, 500, Cross(990, 100, 3000, 3), Cross(2000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([left, right]);

        Assert.All(owners.SelectMany(static chain => chain), static owner => Assert.Null(owner));
    }

    [Fact]
    public void TwoFacesOfOneChainDoNotBothMatchOneNeighbourFace()
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(1000), Cross(1040, -3000, -100, 5), Cross(2000, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-500, 100, 3000, 3), Cross(1020, 100, 3000, 6), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([corridor, room]);

        Assert.Equal(1, DimensionAnalysis.FindDuplicateIndex(corridor, 1, room));
        Assert.Equal(-1, DimensionAnalysis.FindDuplicateIndex(corridor, 2, room));
        Assert.Null(owners[0][2]);
        Assert.Equal((1, DuplicateKind.Opening), DimensionAnalysis.FindDuplicateWitnesses(corridor, room));
    }

    [Fact]
    public void PerimeterKeepsFacadeOpeningEvenWhenDenser()
    {
        ChainFact perimeter = Horizontal(0, -1500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2)) with { IsPerimeter = true, RoomCount = 0, Weight = BoundaryWeight.Insulation };
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([perimeter, room]);

        Assert.All(owners[0], static owner => Assert.Null(owner));
        Assert.Equal([null, new LedgerOwner(0, 1), new LedgerOwner(0, 2), null], owners[1]);
    }

    [Fact]
    public void LineTotalCanOutweighOwnCrossingBonus()
    {
        WitnessFact first = Jamb(200) with { CrossesLine = true };
        WitnessFact second = Jamb(400) with { CrossesLine = true };
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), first, second, Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), first, second, Cross(3000, 100, 3000, 4));
        ChainFact plainRoom = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([corridor, room]);
        LedgerOwner?[][] crossingWins = ReferenceLedger.AssignWitnessOwners([corridor, plainRoom]);

        Assert.Equal([null, new LedgerOwner(1, 1), new LedgerOwner(1, 2), null], owners[0]);
        Assert.Equal(owners[0], crossingWins[0]);
        Assert.All(crossingWins[1], static owner => Assert.Null(owner));
    }

    [Fact]
    public void LabelsTakeWidthFromDigitsOfSegmentValue()
    {
        List<LabelFact> labels = ReferenceLedger.BuildSegmentLabels([Jamb(12400), Jamb(0), Jamb(625), Jamb(625)], Width, 250);

        Assert.Equal([300.0, 500.0], labels.Select(static label => label.WidthMm));
    }

    private static double Width(int chars) => chars * 100;

    private static ChainFact Horizontal(long id, double perpMm, params WitnessFact[] witnesses)
        => new(id, false, 1, 0, perpMm, witnesses, ReferenceLedger.BuildSegmentLabels(witnesses, Width, 250), 3000, string.Empty, 0,
            Score: DimLineScore.Calculate(3000, null, 0.5, DimensionReferenceDensity.MeasureSpacing([.. witnesses.Select(static witness => witness.AlongMm)])));

    private static WitnessFact Jamb(double alongMm) => new(alongMm, -100, 100, CommonWall, WitnessHost.Along);

    private static WitnessFact Cross(double alongMm, double perpMin, double perpMax, long host)
        => new(alongMm, perpMin, perpMax, host, WitnessHost.Crossing);
}
