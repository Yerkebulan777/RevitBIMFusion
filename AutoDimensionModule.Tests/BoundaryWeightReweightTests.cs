using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Обычный пересчёт веса DimLine.WithBoundaryWeight: «липкий» старт для помещений, Id-старт для периметра,
// тай-брейк хоста (Docs/AutoDimension-Model.md, «Выбор хоста»).
public sealed class BoundaryWeightReweightTests
{
    [Theory]
    [InlineData(false, 5L, 5L)]
    [InlineData(true, 5L, 5L)]
    [InlineData(false, 0L, 3L)]
    [InlineData(true, 0L, 3L)]
    public void OrdinaryReweightUsesSameHostTieBreak(bool reverseIds, long previousHost, long expectedHost)
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        long[] ids = reverseIds ? [5, 3] : [3, 5];
        DimLine line = RoomLine(10) with
        {
            Weight = BoundaryWeight.Brickwork,
            HostId = previousHost,
            Adopted = ids.ToDictionary(static id => id, static _ => "reach"),
        };

        DimLine weighted = line.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Brickwork, weighted.Weight);
        Assert.Equal(expectedHost, weighted.HostId);
        string expectedWhy = expectedHost == 5 ? "кладка 5" : "кладка";
        Assert.Equal(expectedWhy, weighted.WeightWhy);
    }

    [Fact]
    public void OrdinaryReweightKeepsStickyWeightEvenWithoutHost()
    {
        DimLine line = RoomLine(10) with
        {
            HostId = 0,
            Adopted = new Dictionary<long, string> { [4] = "reach" },
        };

        DimLine weighted = line.WithBoundaryWeight(WeightedView());

        Assert.Same(line, weighted);
        Assert.Equal(BoundaryWeight.Insulation, weighted.Weight);
    }

    [Fact]
    public void PerimeterReweightStartsFromIdsRatherThanPreviousWeight()
    {
        DimLine line = RoomLine(10) with
        {
            Rooms = [],
            Adopted = new Dictionary<long, string> { [4] = "contour" },
        };

        DimLine weighted = line.WithBoundaryWeight(WeightedView());

        Assert.Equal(BoundaryWeight.Auxiliary, weighted.Weight);
        Assert.Equal(4L, weighted.HostId);
        Assert.Equal("бетон", weighted.WeightWhy);
    }

    private static View WeightedView()
    {
        var view = new View();
        view.Document.Elements[new ElementId(1)] = new WeightedBoundaryElement(BoundaryWeight.Insulation, "прослойка");
        view.Document.Elements[new ElementId(2)] = new WeightedBoundaryElement(BoundaryWeight.Insulation, "толщина");
        view.Document.Elements[new ElementId(3)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка");
        view.Document.Elements[new ElementId(4)] = new WeightedBoundaryElement(BoundaryWeight.Auxiliary, "бетон");
        return view;
    }

    private static DimLine RoomLine(double areaM2)
    {
        double areaFtSq = areaM2 / UnitManager.FootSqToMeterSq(1);
        return new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 10, 2, [new RoomRef(new ElementId(10), areaFtSq)])
        {
            Weight = BoundaryWeight.Insulation,
            HostId = 1,
            WeightWhy = "прослойка",
            TraceId = 11,
        };
    }
}
