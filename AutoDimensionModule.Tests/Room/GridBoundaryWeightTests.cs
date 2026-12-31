using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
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
        var grid = new PlanWallAxes.Axis(new XYZ(finalLength, -1, 0), XYZ.BasisY, 2, 0, gridId.Value);
        var targets = new RoomLineReach.ReachTargets([grid], []);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, RoomLineReach.Limits.FromThresholds());
        DimLine adopted = moved.WithAdopted(hosts.Select(ElementIdHelper.Create), "reach");
        DimLine fresh = new DimLineContext(view, new DimensionReferenceCounter(), [], [], new TraceIds()).PrepareAndScoreLine(adopted);

        Assert.Equal(finalLength, fresh.Length, 6);
        Assert.Equal(line.Weight, fresh.Weight);
        Assert.Equal(line.HostId, fresh.HostId);
        Assert.Equal(line.WeightWhy, fresh.WeightWhy);
        Assert.Contains(gridId, fresh.BoundaryElementIds);
        Assert.Equal("reach", fresh.Adopted[gridId.Value]);
        Assert.NotNull(fresh.Score);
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

        // Grid не даёт голоса: вес остаётся за элементом списка, хост — прежний среди победивших, иначе меньший Id.
        Assert.Equal(weight, refreshed.Weight);
        Assert.Equal(7L, refreshed.HostId);
        Assert.Equal("исходная грань", refreshed.WeightWhy);
        Assert.Contains(gridId, refreshed.BoundaryElementIds);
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

        // Ничья 1:1 (RoomHole против Auxiliary) — берётся более приоритетный вес; Grid голоса не даёт.
        Assert.Equal(BoundaryWeight.RoomHole, refreshed.Weight);
        Assert.Equal(7L, refreshed.HostId);
        Assert.Equal("исходная грань", refreshed.WeightWhy);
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
            IsPerimeter = true,
            OwnBoundaryElementIds = [],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>(),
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
        DimLine perimeter = RoomLine(BoundaryWeight.RoomHole) with { Rooms = [], IsPerimeter = true, OwnBoundaryElementIds = [], ElementWeights = new Dictionary<long, BoundaryWeightVote>() };
        DimLine adopted = perimeter.WithAdopted([gridId, hostId], "contour");

        DimLine refreshed = adopted.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Auxiliary, refreshed.Weight);
        Assert.Equal(hostId.Value, refreshed.HostId);
        Assert.Equal("not a wall: Element", refreshed.WeightWhy);
        Assert.Contains(gridId, refreshed.BoundaryElementIds);
    }

    private static DimLine RoomLine(BoundaryWeight weight) =>
        new(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [new RoomRef(new ElementId(1), 100)])
        {
            Weight = weight,
            HostId = 7,
            WeightWhy = "исходная грань",
            OwnBoundaryElementIds = [new ElementId(7)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [7] = new(weight, "исходная грань") },
        };
}
