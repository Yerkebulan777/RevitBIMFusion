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
        Assert.Equal([new KeptDuplicate(0, 1, 1, KeepReason.EndNotCovered, KeepReason.EndNotCovered)], new ReferenceLedger.Placement([left, right]).DescribeKeptDuplicates());
    }

    [Fact]
    public void GivenDuplicateIsNotReportedAsKept()
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));

        Assert.Empty(new ReferenceLedger.Placement([corridor, room]).DescribeKeptDuplicates());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DonorKeepsFacesUntilOwnerConfirmsActualWitnesses(bool partial)
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));
        var placement = new ReferenceLedger.Placement([corridor, room]);

        Assert.Equal([1, 0], placement.Order);
        Assert.False(placement.IsOwner(0));
        Assert.True(placement.IsOwner(1));
        Assert.Equal([true, true, true, true], placement.GetRetainedReferences(0));
        placement.ConfirmAcceptedReferences(1, partial ? [true, true, false, true] : [true, true, true, true]);

        bool[] expected = partial ? [true, false, true, true] : [true, false, false, true];
        Assert.Equal(expected, placement.GetRetainedReferences(0));
        Assert.Equal([true, true, true, true], placement.GetRetainedReferences(1));
    }

    [Fact]
    public void FailedOwnerLeavesAllDonorReferencesAvailable()
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));
        var placement = new ReferenceLedger.Placement([corridor, room]);

        foreach (int chain in placement.Order)
        {
            Assert.Equal([true, true, true, true], placement.GetRetainedReferences(chain));
            if (chain == 0)
            {
                placement.ConfirmAcceptedReferences(chain, [true, true, true, true]);
            }
        }
    }

    [Fact]
    public void PlacementKeepsPerimeterThenHorizontalThenVerticalEvenWhenPerimeterGives()
    {
        ChainFact room = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(1000), Jamb(2000), Cross(4000, -3000, -100, 2));
        ChainFact perimeter = Horizontal(1, 500, Jamb(1000), Jamb(2000), Cross(2300, 100, 3000, 3)) with { IsPerimeter = true, RoomCount = 0, Weight = BoundaryWeight.Insulation };
        ChainFact vertical = Horizontal(2, 10000, Jamb(0), Jamb(5000)) with { Dx = 0, Dy = 1 };
        var placement = new ReferenceLedger.Placement([room, perimeter, vertical]);

        Assert.Equal([1, 0, 2], placement.Order);
        Assert.Equal([true, true, true], placement.GetRetainedReferences(1));
    }

    [Fact]
    public void PlacementOrdersDenserChainsFirstAndBreaksTiesByInputIndex()
    {
        ChainFact sparse = Horizontal(0, 0, Cross(0, -100, 100, 1), Cross(4000, -100, 100, 2));
        ChainFact dense = Horizontal(1, 10000, Cross(0, -100, 100, 3), Cross(500, -100, 100, 4));
        ChainFact sameDensity = dense with { DimensionId = 2, PerpMm = 20000 };
        var placement = new ReferenceLedger.Placement([sparse, dense, sameDensity]);

        Assert.Equal([1, 2, 0], placement.Order);
    }
    [Fact]
    public void MutualGiversExpectFaceToStayWhenOwnerIsPlacedLater()
    {
        ChainFact right = Horizontal(0, -500, Jamb(1000), Jamb(2000), Cross(3000, -3000, -100, 1));
        ChainFact left = Horizontal(1, 500, Cross(0, 100, 3000, 2), Jamb(1000), Jamb(2000));
        var placement = new ReferenceLedger.Placement([right, left]);
        Assert.Equal(new LedgerOwner(1, 1), placement.Owners[0][0]);
        Assert.Equal(new LedgerOwner(0, 1), placement.Owners[1][2]);

        foreach (int chain in placement.Order)
        {
            Assert.Equal(placement.GetExpectedReferences(chain), placement.GetRetainedReferences(chain));
            placement.ConfirmAcceptedReferences(chain, [true, true, true]);
        }

        Assert.Contains(false, placement.GetExpectedReferences(placement.Order[1]));
        Assert.DoesNotContain(false, placement.GetExpectedReferences(placement.Order[0]));
    }

    [Fact]
    public void FacePassedOnByOwnerReturnsToFirstChainInForecastAsInFact()
    {
        ChainFact first = Horizontal(0, -2000, Jamb(1000), Cross(1200, -3000, -1000, 1));
        ChainFact middle = Horizontal(1, 0, Cross(700, -500, 500, 2), Jamb(1000), Cross(1300, -500, 500, 3));
        ChainFact last = Horizontal(2, 1500, Cross(0, 1000, 2000, 4), Jamb(1000), Cross(2000, 1000, 2000, 5));
        last = last with { Score = last.Score!.Value with { TextMargin = 0.25 } };
        var placement = new ReferenceLedger.Placement([first, middle, last]);
        Assert.Equal(new LedgerOwner(1, 1), placement.Owners[0][0]);
        Assert.Equal(new LedgerOwner(2, 1), placement.Owners[1][1]);
        Assert.Equal([2, 1, 0], placement.Order);

        foreach (int chain in placement.Order)
        {
            bool[] keep = placement.GetRetainedReferences(chain);
            Assert.Equal(keep, placement.GetExpectedReferences(chain));
            placement.ConfirmAcceptedReferences(chain, keep);
        }

        Assert.Equal([true, false, true], placement.GetExpectedReferences(1));
        Assert.Equal([true, true], placement.GetExpectedReferences(0));
    }

    [Fact]
    public void FaceStaysWhenOwnerGivesAwayAllItsFacesAndCreatesNoDimension()
    {
        ChainFact first = Horizontal(0, -2000, Jamb(1000), Cross(1200, -3000, -1000, 1));
        ChainFact middle = Horizontal(1, 0, Cross(700, -500, 500, 2), Cross(850, -500, 500, 6), Jamb(1000), Cross(1300, -500, 500, 3));
        ChainFact last = Horizontal(2, 1500, Cross(0, 1000, 2000, 4), Cross(700, 1000, 2000, 2), Jamb(1000), Cross(1300, 1000, 2000, 3), Cross(2000, 1000, 2000, 5));
        middle = middle with { Score = middle.Score!.Value with { TextMargin = 1 } };
        last = last with { Score = last.Score!.Value with { TextMargin = 0.5 } };
        var placement = new ReferenceLedger.Placement([first, middle, last]);
        Assert.Equal(new LedgerOwner(1, 2), placement.Owners[0][0]);
        Assert.Single(placement.Owners[1], static owner => owner is null);

        Assert.Equal([false, true, false, false], placement.GetExpectedReferences(1));
        Assert.Equal([true, true], placement.GetExpectedReferences(0));
    }

    [Fact]
    public void ConfirmationRejectsWrongWitnessCountWithoutReleasingDonor()
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));
        var placement = new ReferenceLedger.Placement([corridor, room]);

        Assert.Throws<ArgumentException>(() => placement.ConfirmAcceptedReferences(1, [true]));
        Assert.Equal([true, true, true, true], placement.GetRetainedReferences(0));
    }

    [Fact]
    public void ConfirmationDoesNotFollowLaterChangesToAdapterMask()
    {
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));
        var placement = new ReferenceLedger.Placement([corridor, room]);
        bool[] landed = [true, true, false, true];

        placement.ConfirmAcceptedReferences(1, landed);
        landed[2] = true;

        Assert.Equal([true, false, true, true], placement.GetRetainedReferences(0));
    }
    private static double Width(int chars) => chars * 100;

    private static ChainFact Horizontal(long id, double perpMm, params WitnessFact[] witnesses)
        => new(id, false, 1, 0, perpMm, witnesses, ReferenceLedger.BuildSegmentLabels(witnesses, Width, 250), 3000, string.Empty, 0,
            Score: DimLineScore.Calculate(3000, null, 0.5, DimensionReferenceDensity.MeasureSpacing([.. witnesses.Select(static witness => witness.AlongMm)])));

    private static WitnessFact Jamb(double alongMm) => new(alongMm, -100, 100, CommonWall, WitnessHost.Along);

    private static WitnessFact Cross(double alongMm, double perpMin, double perpMax, long host)
        => new(alongMm, perpMin, perpMax, host, WitnessHost.Crossing);
}
