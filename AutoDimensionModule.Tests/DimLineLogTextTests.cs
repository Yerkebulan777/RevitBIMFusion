using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineLogTextTests
{
    [Fact]
    public void PoseNamesHorizontalPlusY()
    {
        string pose = DimLineLogText.FormatGeometry(
            XYZ.BasisX,
            XYZ.BasisY,
            UnitManager.MmToFoot(12_000),
            UnitManager.MmToFoot(15_070),
            UnitManager.MmToFoot(8_450));

        Assert.Equal("H n=+Y 12000..15070/8450", pose);
    }

    [Fact]
    public void PoseNamesVerticalMinusX()
    {
        string pose = DimLineLogText.FormatGeometry(
            XYZ.BasisY,
            XYZ.BasisX.Negate(),
            UnitManager.MmToFoot(1_000),
            UnitManager.MmToFoot(4_070),
            UnitManager.MmToFoot(-250));

        Assert.Equal("V n=-X 1000..4070/-250", pose);
    }

    [Fact]
    public void PoseTreatsNegativeXDirectionAsHorizontal()
    {
        string pose = DimLineLogText.FormatGeometry(
            XYZ.BasisX.Negate(),
            XYZ.BasisY,
            0,
            UnitManager.MmToFoot(1_000),
            0);

        Assert.Equal("H n=+Y 0..1000/0", pose);
    }

    [Fact]
    public void PoseUsesDegreesWhenNotCardinal()
    {
        double radians = 37.0 * Math.PI / 180.0;
        var direction = new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
        var normal = new XYZ(-Math.Sin(radians), Math.Cos(radians), 0);

        string pose = DimLineLogText.FormatGeometry(direction, normal, 0, UnitManager.MmToFoot(1_000), 0);

        Assert.Equal("37° n=127° 0..1000/0", pose);
    }

    [Fact]
    public void HostWhyPrefersOwnIdOverAdoptedReason()
    {
        Assert.Equal("segment", DimLineLogText.DescribeHostSource(own: true, "reach"));
        Assert.Equal("reach", DimLineLogText.DescribeHostSource(own: false, "reach"));
        Assert.Equal("?", DimLineLogText.DescribeHostSource(own: false, null));
        Assert.Equal("opposite:5164125", DimLineLogText.FormatOppositeRoomReason([0, 5164125, 5164125]));
        Assert.Equal("opposite", DimLineLogText.FormatOppositeRoomReason([]));
    }

    [Fact]
    public void NormalLabelIdentifiesCardinals()
    {
        Assert.Equal("+X", DimLineLogText.FormatNormal(XYZ.BasisX));
        Assert.Equal("-X", DimLineLogText.FormatNormal(XYZ.BasisX.Negate()));
        Assert.Equal("+Y", DimLineLogText.FormatNormal(XYZ.BasisY));
        Assert.Equal("-Y", DimLineLogText.FormatNormal(XYZ.BasisY.Negate()));
    }

    [Fact]
    public void IdsListsOwnAndAdoptedSorted()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            OwnBoundaryElementIds = [new ElementId(202)],
        }.WithAdopted([new ElementId(101)], "reach");

        Assert.Equal("ids=101:reach,202:segment", DimLineLogText.FormatBoundaryIds(line));
    }

    [Fact]
    public void IdsEmptyWithoutHosts()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []);

        Assert.Equal(string.Empty, DimLineLogText.FormatBoundaryIds(line));
    }

    [Fact]
    public void IdDeltaShowsAddedAndRemoved()
    {
        var before = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            OwnBoundaryElementIds = [new ElementId(101)],
        };
        var after = before.WithAdopted([new ElementId(202)], "reach") with
        {
            OwnBoundaryElementIds = [],
        };

        Assert.Equal("Δids=+202:reach -101", DimLineLogText.FormatBoundaryIdChanges(before, after));
        Assert.Equal(string.Empty, DimLineLogText.FormatBoundaryIdChanges(before, before));
    }

    [Fact]
    public void IdsMarksReasonlessAdoptedAsUnknown()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []).WithAdopted([new ElementId(101)], string.Empty);

        Assert.Equal("ids=101:?", DimLineLogText.FormatBoundaryIds(line));
    }

    [Fact]
    public void IdDeltaLabelsAddedByNewOwnSet()
    {
        var before = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []);
        var after = before with { OwnBoundaryElementIds = [new ElementId(303)] };

        Assert.Equal("Δids=+303:segment", DimLineLogText.FormatBoundaryIdChanges(before, after));
    }
}
