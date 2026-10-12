using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class GridBoundaryWeightTests
{
    [Theory]
    [InlineData(525)]
    [InlineData(825)]
    public void GridReachPreservesRoomHoleWeightAndHost(double finalLengthMm)
    {
        var view = new View();
        var gridId = new ElementId(41);
        view.Document.Elements[gridId] = new Grid();
        double initialLength = UnitManager.MmToFoot(finalLengthMm - 225);
        double finalLength = UnitManager.MmToFoot(finalLengthMm);
        DimLine line = RoomLine(BoundaryWeight.RoomHole) with { AlongMax = initialLength };
        var grid = new RoomHoleGridReach.Axis(new XYZ(finalLength, -1, 0), XYZ.BasisY, 2, 0, gridId.Value);
        var targets = new RoomHoleGridReach.HoleTargets([grid], []);

        (DimLine moved, List<long> hosts) = RoomLineReach.Resolve(line, targets, [], RoomLineReach.Limits.Current());
        DimLine adopted = moved.WithAdopted(hosts.Select(ElementIdHelper.Create), "reach");
        ILookup<long, RoomHoleGridReach.Axis> own = Array.Empty<RoomHoleGridReach.Axis>().ToLookup(axis => axis.HostId);
        DimLine fresh = adopted.WithFresh(view, new DimensionReferenceCounter(), [], own);

        Assert.Equal(finalLength, fresh.Length, 6);
        Assert.Equal(line.Weight, fresh.Weight);
        Assert.Equal(line.HostId, fresh.HostId);
        Assert.Equal(line.WeightWhy, fresh.WeightWhy);
        Assert.Contains(gridId, fresh.BoundaryElementIds);
        Assert.Equal("reach", fresh.Adopted[gridId.Value]);
        DimLineScore score = Assert.IsType<DimLineScore>(fresh.Score);
        Assert.Equal(DimLineScore.WeightShare(line.Weight), score.Weight);
        Assert.Equal(fresh, fresh.WithBoundaryWeight(view));
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation)]
    [InlineData((int)BoundaryWeight.RoomHole)]
    [InlineData((int)BoundaryWeight.Brickwork)]
    [InlineData((int)BoundaryWeight.Auxiliary)]
    [InlineData((int)BoundaryWeight.Invisible)]
    public void AdoptedGridNeverBecomesWeightHost(int weightValue)
    {
        var weight = (BoundaryWeight)weightValue;
        var view = new View();
        var gridId = new ElementId(41);
        view.Document.Elements[gridId] = new Grid();
        DimLine line = RoomLine(weight) with { HostId = 0, WeightWhy = string.Empty };
        DimLine adopted = line.WithAdopted([gridId], "opposite");

        DimLine refreshed = adopted.WithBoundaryWeight(view);

        Assert.Equal(adopted, refreshed);
        Assert.Contains(gridId, refreshed.BoundaryElementIds);
    }

    [Fact]
    public void NonGridHostStillChangesRoomHoleWeight()
    {
        var view = new View();
        var hostId = new ElementId(42);
        view.Document.Elements[hostId] = new Element();
        DimLine line = RoomLine(BoundaryWeight.RoomHole).WithAdopted([hostId], "reach");

        DimLine refreshed = line.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Auxiliary, refreshed.Weight);
        Assert.Equal(hostId.Value, refreshed.HostId);
        Assert.Equal("не стена: Element", refreshed.WeightWhy);
    }

    [Fact]
    public void GridDoesNotReplaceNonGridWeightHostInMixedIds()
    {
        var view = new View();
        var gridId = new ElementId(41);
        var hostId = new ElementId(42);
        view.Document.Elements[gridId] = new Grid();
        view.Document.Elements[hostId] = new Element();
        DimLine line = RoomLine(BoundaryWeight.RoomHole).WithAdopted([gridId, hostId], "reach");

        DimLine refreshed = line.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Auxiliary, refreshed.Weight);
        Assert.Equal(hostId.Value, refreshed.HostId);
        Assert.Equal("не стена: Element", refreshed.WeightWhy);
        Assert.Contains(gridId, refreshed.BoundaryElementIds);
        Assert.Contains(hostId, refreshed.BoundaryElementIds);
    }

    [Fact]
    public void PerimeterWithOnlyGridKeepsWeightWithoutChoosingHost()
    {
        var view = new View();
        var gridId = new ElementId(41);
        view.Document.Elements[gridId] = new Grid();
        DimLine perimeter = RoomLine(BoundaryWeight.RoomHole) with
        {
            Rooms = [],
            OwnBoundaryElementIds = [],
            HostId = 0,
            WeightWhy = string.Empty,
        };
        DimLine adopted = perimeter.WithAdopted([gridId], "contour");

        DimLine refreshed = adopted.WithBoundaryWeight(view);

        Assert.Equal(adopted, refreshed);
        Assert.Contains(gridId, refreshed.BoundaryElementIds);
    }

    [Fact]
    public void PerimeterChoosesNonGridWeightHost()
    {
        var view = new View();
        var gridId = new ElementId(41);
        var hostId = new ElementId(42);
        view.Document.Elements[gridId] = new Grid();
        view.Document.Elements[hostId] = new Element();
        DimLine perimeter = RoomLine(BoundaryWeight.RoomHole) with { Rooms = [], OwnBoundaryElementIds = [] };
        DimLine adopted = perimeter.WithAdopted([gridId, hostId], "contour");

        DimLine refreshed = adopted.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Auxiliary, refreshed.Weight);
        Assert.Equal(hostId.Value, refreshed.HostId);
        Assert.Equal("не стена: Element", refreshed.WeightWhy);
        Assert.Contains(gridId, refreshed.BoundaryElementIds);
    }

    private static DimLine RoomLine(BoundaryWeight weight) =>
        new(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [new RoomRef(new ElementId(1), 100, XYZ.Zero)])
        {
            Weight = weight,
            HostId = 7,
            WeightWhy = "исходная грань",
            OwnBoundaryElementIds = [new ElementId(7)],
        };
}
