using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DuplicateLineGeometryTests
{
    [Theory]
    [InlineData(299, 0, false)]
    [InlineData(300, 0, true)]
    [InlineData(301, 0, true)]
    [InlineData(500, 15, true)]
    [InlineData(500, -15, true)]
    [InlineData(500, 15.01, false)]
    public void GeometryControlsPartnersAndWinner(double overlap, double delta, bool expected)
    {
        var first = Line(1, 1, overlap, 0, [0, 500]);
        var second = Line(2, 2, overlap, 1400, [delta, 500 + delta]);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.Equal(expected, result[0].Partners.Length == 1);
        Assert.Equal(expected, result[0].Removal is not null);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarLinesWithThreeHundredMillimetresOverlapCanBeRemoved()
    {
        var first = Line(1, 1, 300, 0, [0, 200]);
        var second = Line(2, 2, 300, 1400, [0, 200, 250]);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.NotNull(result[0].Removal);
    }

    [Fact]
    public void OverlapSettingRequiresAtLeastThreeHundredMillimetres()
    {
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(item => item.Name == nameof(DimensionThresholds.DuplicateLineMinOverlapMm));
        Assert.False(info.TryParse("299", out _));
        Assert.True(info.TryParse("300", out _));
    }

    [Fact]
    public void OneFaceCannotMatchTwoFaces()
    {
        var first = Line(1, 1, 500, 0, [0, 10]);
        var second = Line(2, 2, 500, 1400, [5, 500]);
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.All(result, item => Assert.Empty(item.Partners));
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
        var first = Line(1, 1, 1000, 0, [0, 500]);
        var second = Line(2, 2, 1000, 1400, [100, 600]) with { Faces = first.Faces };
        var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
        Assert.All(result, item => Assert.Empty(item.Partners));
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
        var first = Line(1, 2, 2000, 0, [0, 500]);
        var second = Line(2, 1, 2000, 2500, [0, 500]) with
        {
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
    public void SimilarLineWithAlongFaceBeyondLimitIsRemoved()
    {
        var first = Line(1, 2, 2000, 0, [0, 500, 1000]) with
        {
            FaceCenters = [new XYZ(0, 0, 0), new XYZ(UnitManager.MmToFoot(500), 0, 0), new XYZ(UnitManager.MmToFoot(1000), 0, 0)]
        };
        double offsetFt = UnitManager.MmToFoot(2900);
        var second = Line(2, 1, 2000, 2900, [0, 500, 1500]) with
        {
            AlongFaces = ["2:2"],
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

    private static DuplicateLineFilter.Candidate Line(int trace, double score, double length, double offset, double[] faces)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(length), UnitManager.MmToFoot(offset), []) { Weight = BoundaryWeight.RoomHole };
        return new([trace], [.. faces.Select((_, i) => trace + ":" + i)], score, trace, line) { FaceAlongMm = faces };
    }
}
