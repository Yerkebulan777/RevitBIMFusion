using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DuplicateLineGeometryTests
{
    [Fact]
    public void TwoFacesFromOneDonorDoNotBlockAdoption()
    {
        var winner = Line(1, 2, 2000, 0, [0, 500]) with { FaceHostIds = [10, 11] };
        var donor = Line(2, 1, 2000, 800, [0, 500, 1200, 1400]) with { FaceHostIds = [10, 11, 12, 13] };
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, -1, 0), XYZ.BasisX, 10, 0, 12),
            new(new XYZ(0, 1, 0), XYZ.BasisX, 10, 0, 13),
        ];

        var decisions = DuplicateLineFilter.SelectSurvivingLines([winner, donor], axes.ToLookup(w => w.HostId));
        Assert.NotNull(decisions[1].Removal);
    }

    [Theory]
    // No containment: overlap ≥ (1000 + 1100) / 4 = 525 → boundary between 524 and 525.
    [InlineData(524, false)]
    [InlineData(525, true)]
    public void GeometryControlsPartnersAndWinner(double overlap, bool expected)
    {
        var first = Line(1, 1, 1000, 0, [0, 500], BoundaryWeight.Brickwork);
        var second = Line(2, 2, 1100, 1400, [overlap - 1000, overlap - 500], BoundaryWeight.Brickwork);
        double startMm = 1000 - overlap;
        second = second with { Line = second.Line with { AlongMin = UnitManager.MmToFoot(startMm), AlongMax = UnitManager.MmToFoot(startMm + 1100) } };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.Equal(expected, result[0].Partners.Length == 1);
        Assert.Equal(expected, result[0].Removal is not null);
        Assert.Null(result[1].Removal);
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void RelatedLinesFromDifferentRoomsShareTheThreeMeterLimit(double offset, bool removed)
    {
        var first = Line(1, 1, 1000, 0, [0, 500], BoundaryWeight.Brickwork);
        var second = Line(2, 2, 1000, offset, [0, 500], BoundaryWeight.Brickwork);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);

        Assert.Equal(removed, result[0].Removal is not null);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void LargeRoomsBreakTheTieTowardTheirOwnCenter()
    {
        var first = Line(1, 5.004, 1000, 0, [0, 500]);
        var second = Line(2, 5, 1000, 0, [0, 500]);
        var room = new RoomRef(new ElementId(1), 120) { Center = new XYZ(0, -2, 0) };
        first = first with { Line = first.Line with { Rooms = [room], BuildingCenter = new XYZ(0, 2, 0) } };
        second = second with { Line = first.Line with { ShiftNormal = XYZ.BasisY.Negate() } };

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);

        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void ShortLineFullyInsideLongLineStillPairs()
    {
        // Cap at the shorter length: full containment pairs even when half of the average (1975 mm) is larger.
        var first = Line(1, 1, 6000, 0, [0, 1900], BoundaryWeight.Brickwork);
        var second = Line(2, 2, 1900, 1400, [0, 1900], BoundaryWeight.Brickwork);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void ShortLinesPairOnAdaptiveOverlap()
    {
        // 395 mm lines: the former fixed 500 mm gate rejected them; half of the average length (197.5 mm) accepts.
        var first = Line(1, 1, 395, 0, [0, 395], BoundaryWeight.Brickwork);
        var second = Line(2, 2, 395, 1400, [0, 395], BoundaryWeight.Brickwork);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarLinesWithFiveHundredMillimetresOverlapCanBeRemoved()
    {
        var first = Line(1, 1, 500, 0, [0, 200]);
        var second = Line(2, 2, 500, 1400, [0, 200, 250]);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[0].Removal);
    }

    [Fact]
    public void OneFaceCannotMatchTwoFaces()
    {
        var first = Line(1, 1, 500, 0, [0, 10], BoundaryWeight.Brickwork);
        var second = Line(2, 2, 500, 1400, [5, 500], BoundaryWeight.Brickwork);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.All(result, item => Assert.Equal(1, item.DuplicateCount));
    }

    [Fact]
    public void OppositeDirectionProjectsIntoCommonAxis()
    {
        var first = Line(1, 1, 500, 0, [0, 500]);
        var second = Line(2, 2, 500, -1400, [0, 500]);
        second = second with { Line = second.Line with { Direction = XYZ.BasisX.Negate(), ShiftNormal = XYZ.BasisY.Negate(), AlongMin = -UnitManager.MmToFoot(500), AlongMax = 0 } };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[0].Removal);
    }

    [Fact]
    public void SameReferencesDoNotOverrideGeometricDistance()
    {
        var first = Line(1, 1, 1000, 0, [0, 500], BoundaryWeight.Brickwork);
        var second = Line(2, 2, 1000, 1400, [100, 600], BoundaryWeight.Brickwork) with { Faces = first.Faces };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.All(result, item => Assert.Empty(item.Partners));
    }

    [Theory]
    [InlineData(30, 7, true)]
    [InlineData(50, 8, true)]
    [InlineData(50.01, 8, false)]
    [InlineData(0, 8, true)]
    public void OneGeometricFaceWithinFiftyMillimetresIsEnough(double secondFace, long secondHost, bool expected)
    {
        var first = Line(1, 1, 1000, 0, [0, 500]) with { FaceHostIds = [7, 5] };
        var second = Line(2, 2, 1400, 1100, [secondFace, 1300]) with { FaceHostIds = [secondHost, 6] };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.Equal(expected, result[0].Removal is not null);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void HostDuplicatesAreMatchedBeforeGeometricOnes()
    {
        // Geometry alone would pair 0 with 10 (hosts 7 and 8) and leave the host-8 face at 20 unpaired.
        var first = Line(1, 1, 1000, 0, [0, 20]) with { FaceHostIds = [7, 8] };
        var second = Line(2, 2, 1400, 1100, [10, 1300]) with { FaceHostIds = [8, 6] };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void MissingPositionsCannotProduceAPair()
    {
        var first = Line(1, 1, 500, 0, [0, 500]);
        var second = Line(2, 2, 500, 1400, [0, 500]) with { FaceAlongMm = [] };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.All(result, item => Assert.Empty(item.Partners));
    }

    [Fact]
    public void SimilarLineWithTransferredFaceBeyondLimitIsNotRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1000), 0, 0)]
        };
        double offsetFt = UnitManager.MmToFoot(2900);
        var second = Line(2, 1, 2000, 2900, [0, 500, 1500]) with
        {
            FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(UnitManager.MmToFoot(500), offsetFt, 0), new XYZ(UnitManager.MmToFoot(1500), offsetFt, 0)]
        };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithTransferredFaceWithinLimitIsRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1000), 0, 0)]
        };
        double offsetFt = UnitManager.MmToFoot(1100);
        var second = Line(2, 1, 2000, 1100, [0, 500, 1500]) with
        {
            FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(UnitManager.MmToFoot(500), offsetFt, 0), new XYZ(UnitManager.MmToFoot(1500), offsetFt, 0)]
        };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SameFacesCandidateBeyondLimitIsRemoved()
    {
        RoomRef room = new(new ElementId(100), 100);
        DuplicateLineFilter.Candidate first = Line(1, 2, 2000, 0, [0, 500]);
        first = first with { Line = first.Line with { Rooms = [room] } };
        DuplicateLineFilter.Candidate second = Line(2, 1, 2000, 2500, [0, 500]);
        second = second with
        {
            Line = second.Line with { Rooms = [room] },
            Faces = first.Faces,
            FaceAlongMm = first.FaceAlongMm
        };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[1].Removal);
        Assert.True(result[1].Removal!.Value.SameFaces);
    }

    [Fact]
    public void SimilarLineWithTransferredFaceAtExactLimitIsRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1000), 0, 0)]
        };
        double offsetFt = UnitManager.MmToFoot(1500);
        var second = Line(2, 1, 2000, 1500, [0, 500, 1500]) with
        {
            FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(UnitManager.MmToFoot(500), offsetFt, 0), new XYZ(UnitManager.MmToFoot(1500), offsetFt, 0)]
        };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithAlongFaceBeyondLimitIsNotRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1000), 0, 0)]
        };
        double offsetFt = UnitManager.MmToFoot(2900);
        var second = Line(2, 1, 2000, 2900, [0, 500, 1500]) with
        {
            FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(UnitManager.MmToFoot(500), offsetFt, 0), new XYZ(UnitManager.MmToFoot(1500), offsetFt, 0)]
        };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithAlongFaceWithinLimitIsRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1000), 0, 0)]
        };
        double offsetFt = UnitManager.MmToFoot(1200);
        var second = Line(2, 1, 2000, 1200, [0, 500, 1500]) with
        {
            FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(UnitManager.MmToFoot(500), offsetFt, 0), new XYZ(UnitManager.MmToFoot(1500), offsetFt, 0)]
        };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithWallAxisBeyondLimitIsNotRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 1000, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99], // 99 is transferred
        };
        // Wall for host 99 is at Y = 2000 mm (gap 2000 mm > 1500 mm from winner at Y = 0)
        PlanWallAxes.Axis wall99 = new(new XYZ(0, UnitManager.MmToFoot(2000), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, 99);
        var wallLookup = new[] { wall99 }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], wallLookup);
        Assert.Null(result[1].Removal);
    }

    [Theory]
    [InlineData(-800, 800, 1500, true)] // opposite sides, 500 mm apart along the line
    [InlineData(-800, 800, 1400, false)] // opposite sides, 400 mm apart along the line
    [InlineData(800, 1200, 1400, true)] // same side
    [InlineData(-800, 1600, 1500, false)] // loser wall beyond OwnWallMaxMm
    public void SimilarLineAdoptsOppositeSideFaceOnlyWhenSegmentIsAtLeastMinimum(
        double winnerWallMm, double loserWallMm, double loserFaceAlongMm, bool expectedRemoved)
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 800, [0, 500, loserFaceAlongMm]) with
        {
            FaceHostIds = [10, 11, 99],
        };
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(winnerWallMm), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12),
            new(new XYZ(0, UnitManager.MmToFoot(loserWallMm), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99),
        ];

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], axes.ToLookup(static w => w.HostId));
        Assert.Equal(expectedRemoved, result[1].Removal is not null);
    }

    [Fact]
    public void SimilarLineAddingNoWiderSpanIsRemovedEvenWhenWinnerAlreadySpansBeyondLimit()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with { FaceHostIds = [10, 11, 12] };
        var second = Line(2, 1, 2000, 800, [0, 500, 1500]) with { FaceHostIds = [10, 11, 99] };
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(1000), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 10),
            new(new XYZ(0, UnitManager.MmToFoot(-700), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12),
            new(new XYZ(0, UnitManager.MmToFoot(500), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99),
        ];

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], axes.ToLookup(static w => w.HostId));
        Assert.NotNull(result[1].Removal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SimilarLineAllowsAdoptionWhenOppositeSideWallIsPerpendicular(bool winnerHasPerpendicular)
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 800, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99],
        };
        PlanWallAxes.Axis wall12 = winnerHasPerpendicular
            ? new(new XYZ(UnitManager.MmToFoot(1000), UnitManager.MmToFoot(-1900), 0), XYZ.BasisY, UnitManager.MmToFoot(1000), 0, 12)
            : new(new XYZ(0, UnitManager.MmToFoot(-900), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12);
        PlanWallAxes.Axis wall99 = winnerHasPerpendicular
            ? new(new XYZ(0, UnitManager.MmToFoot(900), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99)
            : new(new XYZ(UnitManager.MmToFoot(1500), UnitManager.MmToFoot(900), 0), XYZ.BasisY, UnitManager.MmToFoot(1000), 0, 99);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], new[] { wall12, wall99 }.ToLookup(static w => w.HostId));
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SimilarLineAllowsAdoptionWhenLoserOrOppositeSideWallIsAuxiliary()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 800, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99],
        };
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(-900), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12) { IsAuxiliary = true },
            new(new XYZ(0, UnitManager.MmToFoot(2000), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99) { IsAuxiliary = true },
        ];

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], axes.ToLookup(static w => w.HostId));
        Assert.NotNull(result[1].Removal);
    }

    [Theory]
    [InlineData(false, false, 1200, false)] // opposite-side winner face 200 mm away: blocked
    [InlineData(true, false, 1200, true)] // winner face on an auxiliary host is ignored
    [InlineData(false, true, 1200, false)] // a face on the axis between them does not hide the pair
    [InlineData(false, false, 2500, true)] // far enough
    public void OppositeSideSegmentRuleEdgeCases(bool winnerWallIsAuxiliary, bool winnerHasAxisFaceBetween, double loserFaceAlongMm, bool expectedRemoved)
    {
        double[] winnerFaces = winnerHasAxisFaceBetween ? [0, 500, 1000, 1100] : [0, 500, 1000];
        long[] winnerHosts = winnerHasAxisFaceBetween ? [10, 11, 12, 13] : [10, 11, 12];
        var first = Line(1, 2, 3000, 0, winnerFaces) with { FaceHostIds = winnerHosts };
        var second = Line(2, 1, 3000, 800, [0, 500, loserFaceAlongMm]) with { FaceHostIds = [10, 11, 99] };
        List<PlanWallAxes.Axis> axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(-800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12) { IsAuxiliary = winnerWallIsAuxiliary },
            new(new XYZ(0, UnitManager.MmToFoot(800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99),
        ];
        if (winnerHasAxisFaceBetween)
        {
            axes.Add(new(new XYZ(0, 0, 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 13));
        }

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], axes.ToLookup(static w => w.HostId));
        Assert.Equal(expectedRemoved, result[1].Removal is not null);
    }

    [Fact]
    public void OppositeSideRuleIsSkippedWithoutWallAxes()
    {
        // Without wall axes and face centers every side measures 0, so even faces 200 mm apart across the axis are not blamed.
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with { FaceHostIds = [10, 11, 12] };
        var second = Line(2, 1, 2000, 800, [0, 500, 1200]) with { FaceHostIds = [10, 11, 99] };

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void FaceAdoptedFromOneLoserCountsWhenTheWinnerTakesFacesFromTheNext()
    {
        var winner = Line(1, 9, 2000, 0, [0, 500, 1000]) with { FaceHostIds = [10, 11, 12] };
        var firstLoser = Line(2, 5, 2000, 800, [0, 500, 1500]) with { FaceHostIds = [10, 11, 99] };
        var secondLoser = Line(3, 1, 2000, 800, [0, 500, 1560]) with { FaceHostIds = [10, 11, 98] };
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12),
            new(new XYZ(0, UnitManager.MmToFoot(800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99),
            new(new XYZ(0, UnitManager.MmToFoot(-800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 98),
        ];

        var result = DuplicateLineFilter.SelectSurvivingLines([winner, firstLoser, secondLoser], axes.ToLookup(static w => w.HostId));

        Assert.NotNull(result[1].Removal);
        // 60 mm from the face adopted from the first loser, on the other side of the axis.
        Assert.Null(result[2].Removal);
    }

    [Fact]
    public void OppositeSidePairAlreadyHeldByWinnerIsNotBlamedOnTheTransfer()
    {
        var first = Line(1, 2, 3000, 0, [0, 500, 1000, 1100]) with { FaceHostIds = [10, 11, 12, 13] };
        var second = Line(2, 1, 3000, 800, [0, 500, 2500]) with { FaceHostIds = [10, 11, 99] };
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(-800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 12),
            new(new XYZ(0, UnitManager.MmToFoot(800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 13),
            new(new XYZ(0, UnitManager.MmToFoot(800), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 99),
        ];

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], axes.ToLookup(static w => w.HostId));
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithWallAxisWithinLimitIsRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 1000, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99], // 99 is transferred
        };
        // Wall for host 99 is at Y = 1200 mm (gap 1200 mm <= 1500 mm from winner at Y = 0)
        PlanWallAxes.Axis wall99 = new(new XYZ(0, UnitManager.MmToFoot(1200), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, 99);
        var wallLookup = new[] { wall99 }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], wallLookup);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithDiagonalWallAxisDoesNotBlockFaceAdoption()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 1000, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99],
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1500), UnitManager.MmToFoot(3000), 0)],
        };
        PlanWallAxes.Axis wall99 = new(new XYZ(0, 0, 0), new XYZ(1, 1, 0).Normalize(), UnitManager.MmToFoot(5000), 0, 99);
        var wallLookup = new[] { wall99 }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], wallLookup);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void SimilarLineWithPerpendicularCrossingWallAxisIsRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 1000, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99], // 99 is transferred
        };
        // Perpendicular wall from Y = -1000 to Y = +1000 mm crosses winner at Y = 0 (CalculateWallGap = 0)
        PlanWallAxes.Axis wall99 = new(new XYZ(UnitManager.MmToFoot(1500), UnitManager.MmToFoot(-1000), 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 0, 99);
        var wallLookup = new[] { wall99 }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], wallLookup);
        Assert.NotNull(result[1].Removal);
    }

    [Theory]
    [InlineData(1500, true)]
    [InlineData(1501, false)]
    public void SimilarLineWithNonCrossingPerpendicularWallRespectsOwnWallLimit(double startYMm, bool expectedRemoved)
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 1000, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 99],
        };
        PlanWallAxes.Axis wall99 = new(
            new XYZ(UnitManager.MmToFoot(1500), UnitManager.MmToFoot(startYMm), 0),
            new XYZ(0, 1, 0),
            UnitManager.MmToFoot(1000),
            0,
            99);
        var wallLookup = new[] { wall99 }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], wallLookup);
        Assert.Equal(expectedRemoved, result[1].Removal is not null);
    }

    [Fact]
    public void SimilarLineWithMixedHostsFallsBackToFaceCenterWhenWallAxisMissing()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceHostIds = [10, 11, 12],
        };
        var second = Line(2, 1, 2000, 1000, [0, 500, 1500]) with
        {
            FaceHostIds = [10, 11, 77],
            FaceCenters =
            [
                new XYZ(0, 0, 0),
                new XYZ(UnitManager.MmToFoot(500), 0, 0),
                new XYZ(UnitManager.MmToFoot(1500), UnitManager.MmToFoot(2000), 0),
            ],
        };
        PlanWallAxes.Axis wall10 = new(new XYZ(0, 0, 0), XYZ.BasisX, UnitManager.MmToFoot(2000), 0, 10);
        var wallLookup = new[] { wall10 }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([first, second], wallLookup);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarWinnerDoesNotAdoptFarAuxiliaryFaceOrFalselyCoverThirdLine()
    {
        var winner = Line(1, score: 10, length: 2000, offset: 0, [0, 500]) with { FaceHostIds = [10, 11] };
        var loser = Line(2, score: 5, length: 2000, offset: 1000, [0, 500, 1500]) with { FaceHostIds = [10, 11, 99] };
        var supporter = Line(4, score: 8, length: 3000, offset: 1700, [1600, 1900]) with { FaceHostIds = [12, 13] };
        var third = Line(3, score: 1, length: 2000, offset: 1700, [1500, 1600]) with { FaceHostIds = [99, 12] };
        var farAuxWall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(1800), 0), XYZ.BasisX, UnitManager.MmToFoot(2000), 0, HostId: 99) { IsAuxiliary = true };
        var wallLookup = new[] { farAuxWall }.ToLookup(static w => w.HostId);

        var result = DuplicateLineFilter.SelectSurvivingLines([winner, loser, supporter, third], wallLookup);

        Assert.Null(result[0].Removal);
        Assert.NotNull(result[1].Removal);
        Assert.Null(result[2].Removal);
        Assert.Null(result[3].Removal);
    }

    [Fact]
    public void SelectLinesAndReferencesSkipsFarAuxiliaryTransferStretchAndAlongClear()
    {
        var winnerLine = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(2000), 0, [])
        {
            TraceId = 1,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(10), new ElementId(11)],
            PerpendicularOnly = true,
            // Area 1: the winner must outscore the loser whose faces re-measure to a longer mean segment.
            Score = new DimLineScore(1, 1, 1000),
        };
        var loserLine = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(2000), UnitManager.MmToFoot(1000), [])
        {
            TraceId = 2,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(10), new ElementId(11), new ElementId(99)],
            PerpendicularOnly = true,
            Score = new DimLineScore(0, 0, 1000),
        };
        var winnerInput = new DimensionReferenceSelection.Input(
            winnerLine,
            [10, 11],
            [Face("f10", 10, 0), Face("f11", 11, 500)]);
        var loserInput = new DimensionReferenceSelection.Input(
            loserLine,
            [10, 11, 99],
            [Face("f10", 10, 0), Face("f11", 11, 500), Face("f99", 99, 2200, WitnessHost.Along)]);
        var farAuxWall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(1800), 0), XYZ.BasisX, UnitManager.MmToFoot(2500), 0, HostId: 99) { IsAuxiliary = true };

        DimensionReferenceSelection.Batch batch = DimensionReferenceSelection.SelectLinesAndReferences(
            [winnerInput, loserInput],
            roomCount: 2,
            filterEnabled: true,
            wallAxes: new[] { farAuxWall }.ToLookup(static w => w.HostId));

        DimLine keptWinner = Assert.Single(batch.Rooms);
        Assert.Equal(["f10", "f11"], keptWinner.ReferenceKeys);
        Assert.Equal(UnitManager.MmToFoot(2000), keptWinner.AlongMax, 6);
        Assert.True(keptWinner.PerpendicularOnly);
        Assert.DoesNotContain(keptWinner.BoundaryRawIds, static id => id == 99);

        static DimensionReferenceSelection.Face Face(string key, long hostId, double alongMm, WitnessHost host = WitnessHost.Crossing)
            => new(key, hostId, new DimensionFacePick(100, 1000, alongMm, hostId, Weight: hostId == 99 ? BoundaryWeight.Auxiliary : BoundaryWeight.Brickwork), CrossesLine: host == WitnessHost.Crossing) { Host = host };
    }

    private static DuplicateLineFilter.Candidate Line(int trace, double score, double length, double offset, double[] faces, BoundaryWeight weight = BoundaryWeight.RoomHole)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(length), UnitManager.MmToFoot(offset), []) { Weight = weight };
        // Non-RoomHole lines are related only through a shared element, so the face rule is tested without the RoomHole twin rule.
        return new(weight == BoundaryWeight.RoomHole ? [trace] : [trace, 100], [.. faces.Select((_, i) => trace + ":" + i)], score, trace, line) { FaceAlongMm = faces };
    }
}
