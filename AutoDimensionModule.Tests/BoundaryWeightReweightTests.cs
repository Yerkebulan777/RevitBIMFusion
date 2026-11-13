using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Пересчёт веса DimLine.WithBoundaryWeight: голосование элементов списка, ничья — приоритет,
// хост — прежний среди победивших, иначе меньший Id (Docs/AutoDimension-Model.md, «Вес грани»).
public sealed class BoundaryWeightReweightTests
{
    [Theory]
    [InlineData(false, 5L, 5L)]
    [InlineData(true, 5L, 5L)]
    [InlineData(false, 0L, 3L)]
    [InlineData(true, 0L, 3L)]
    public void ReweightUsesSameHostTieBreak(bool reverseIds, long previousHost, long expectedHost)
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        long[] ids = reverseIds ? [5, 3] : [3, 5];
        DimLine line = RoomLine() with
        {
            Weight = BoundaryWeight.Brickwork,
            HostId = previousHost,
            OwnBoundaryElementIds = [],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>(),
            Adopted = ids.ToDictionary(static id => id, static _ => "reach"),
        };

        DimLine weighted = line.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Brickwork, weighted.Weight);
        Assert.Equal(expectedHost, weighted.HostId);
        string expectedWhy = expectedHost == 5 ? "кладка 5" : "кладка";
        Assert.Equal(expectedWhy, weighted.WeightWhy);
    }

    [Fact]
    public void MajorityOfListBeatsSingleAdoptedElement()
    {
        DimLine line = RoomLine() with
        {
            Adopted = new Dictionary<long, string> { [4] = "reach" },
        };

        DimLine weighted = line.WithBoundaryWeight(WeightedView());

        Assert.Equal(BoundaryWeight.Insulation, weighted.Weight);
        Assert.Equal(1L, weighted.HostId);
        Assert.Equal("прослойка", weighted.WeightWhy);
    }

    [Fact]
    public void RoomLineWithoutOwnVotesResolvesFromList()
    {
        DimLine line = RoomLine() with
        {
            OwnBoundaryElementIds = [],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>(),
            Adopted = new Dictionary<long, string> { [4] = "reach" },
        };

        DimLine weighted = line.WithBoundaryWeight(WeightedView());

        Assert.Equal(BoundaryWeight.Auxiliary, weighted.Weight);
        Assert.Equal(4L, weighted.HostId);
        Assert.Equal("бетон", weighted.WeightWhy);
    }

    [Fact]
    public void AdoptedMajorityReplacesStickyWeight()
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        view.Document.Elements[new ElementId(6)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 6");
        DimLine line = RoomLine() with
        {
            Adopted = new Dictionary<long, string> { [3] = "reach", [5] = "reach", [6] = "reach" },
        };

        DimLine weighted = line.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Brickwork, weighted.Weight);
        Assert.Equal(3L, weighted.HostId);
        Assert.Equal("кладка", weighted.WeightWhy);
    }

    [Fact]
    public void TieTakesHigherPriorityWeight()
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        DimLine line = RoomLine() with
        {
            Adopted = new Dictionary<long, string> { [3] = "reach", [5] = "reach" },
        };

        DimLine weighted = line.WithBoundaryWeight(view);

        // 2 прослойки против 2 кладок: ничья 2:2 → приоритет Insulation.
        Assert.Equal(BoundaryWeight.Insulation, weighted.Weight);
        Assert.Equal(1L, weighted.HostId);
        Assert.Equal("прослойка", weighted.WeightWhy);
    }

    [Fact]
    public void PerimeterReweightStartsFromIdsRatherThanPreviousWeight()
    {
        DimLine line = RoomLine() with
        {
            Rooms = [],
            OwnBoundaryElementIds = [],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>(),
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

    private static DimLine RoomLine()
    {
        double areaFtSq = 10 / UnitManager.FootSqToMeterSq(1);
        return new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 10, 2, [new RoomRef(new ElementId(10), areaFtSq)])
        {
            Weight = BoundaryWeight.Insulation,
            HostId = 1,
            WeightWhy = "прослойка",
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.Insulation, "прослойка"),
                [2] = new(BoundaryWeight.Insulation, "толщина"),
            },
            TraceId = 11,
        };
    }
}
