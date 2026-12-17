using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ShortAuxiliaryRemovalTests
{
    private const double DummyLabelWidthFt = 0.5; // ~152.4 mm

    [Fact]
    public void ExtremeGridAtStartOfChainWithShortSegmentIsRemoved()
    {
        // Grid at 0 mm (extreme), Wall at 100 mm, Wall at 2000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(100, 20, isGrid: false),
            Face(2000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([1, 2], kept);
    }

    [Fact]
    public void ExtremeGridAtEndOfChainWithShortSegmentIsRemoved()
    {
        // Wall at 0 mm, Wall at 1900 mm, Grid at 2000 mm (extreme)
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1900, 20, isGrid: false),
            Face(2000, 30, isGrid: true),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1], kept);
    }

    [Fact]
    public void ExtremeGridWithLongEdgeSegmentIsPreserved()
    {
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(1000, 20, isGrid: false),
            Face(2000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void ShortGridsAtBothEndsAreRemoved()
    {
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(100, 20, isGrid: false),
            Face(1900, 30, isGrid: false),
            Face(2000, 40, isGrid: true),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([1, 2], kept);
    }

    [Fact]
    public void ExtremeGridWithSegmentOverLimitIsRemoved()
    {
        // Grid at 0 mm (extreme), next face at 3500 mm: the edge segment exceeds the limit.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(3500, 20, isGrid: false),
            Face(4500, 30, isGrid: false),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedId = removed.HostId);

        Assert.Equal([1, 2], kept);
        Assert.Equal(10L, removedId);
    }

    [Fact]
    public void ExtremeGridWithSegmentAtLimitIsPreserved()
    {
        // Exactly at the limit: a 3000 mm edge segment keeps the grid.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(3000, 20, isGrid: false),
            Face(4000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void ExtremeGridAtEndWithSegmentOverLimitIsRemoved()
    {
        // Wall at 0 mm, Wall at 1000 mm, Grid at 4500 mm: the trailing edge segment is 3500 mm.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1000, 20, isGrid: false),
            Face(4500, 30, isGrid: true),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedId = removed.HostId);

        Assert.Equal([0, 1], kept);
        Assert.Equal(30L, removedId);
    }

    [Fact]
    public void EdgeAuxiliaryWallWithSegmentOverLimitIsPreserved()
    {
        // Non-grid Auxiliary at the edge: a long edge segment removes only a grid axis.
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Auxiliary),
            Face(3500, 20, weight: BoundaryWeight.Brickwork),
            Face(4500, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void RemovedEdgeGridMakesNextGridEdgeWithAcceptableSegment()
    {
        // Grid at 0 mm is removed (segment 3500); Grid at 3500 mm becomes the edge with segment 500 and stays.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(3500, 20, isGrid: true),
            Face(4000, 30, isGrid: false),
        };

        var removedIds = new List<long>();
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedIds.Add(removed.HostId));

        Assert.Equal([10L], removedIds);
        Assert.Equal([1, 2], kept);
    }

    [Fact]
    public void GridsAtBothEndsWithOverLimitSegmentsAreRemoved()
    {
        // Grid at 0 mm, Wall at 3500 mm, Wall at 4500 mm, Grid at 8000 mm: both edge segments are 3500 mm.
        // The short-circuit removes one edge per pass, so both grids are gone after two passes.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(3500, 20, isGrid: false),
            Face(4500, 30, isGrid: false),
            Face(8000, 40, isGrid: true),
        };

        var removedIds = new List<long>();
        var reasons = new List<string>();
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, reason) =>
            {
                removedIds.Add(removed.HostId);
                reasons.Add(reason);
            });

        Assert.Equal([1, 2], kept);
        Assert.Equal([10L, 40L], removedIds);
        Assert.Equal(["Auxiliary borders segment above 3000 mm", "Auxiliary borders segment above 3000 mm"], reasons);
    }

    [Fact]
    public void ThreeFaceChainStopsAfterFirstEdgeRemoval()
    {
        // Grid at 0 mm, Wall at 3500 mm, Grid at 7000 mm: the left grid is removed (segment 3500 mm over the limit),
        // then the <=2-face guard stops the cascade — the right grid stays even though its edge segment is 3500 mm too.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(3500, 20, isGrid: false),
            Face(7000, 30, isGrid: true),
        };

        var removedIds = new List<long>();
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedIds.Add(removed.HostId));

        Assert.Equal([1, 2], kept);
        Assert.Equal([10L], removedIds);
    }

    [Fact]
    public void OverLimitSegmentThatDoesNotFitReportsShortSegmentReason()
    {
        // Grid at 0 mm with a 3500 mm edge segment that both exceeds the limit and cannot fit its text:
        // the short-segment reason wins.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(3500, 20, isGrid: false),
            Face(4500, 30, isGrid: false),
        };

        string reason = string.Empty;
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(4000),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, text) => reason = text);

        Assert.Equal([1, 2], kept);
        Assert.Equal("Auxiliary borders short segment", reason);
    }

    [Fact]
    public void EdgeGridWithSegmentAtLimitAtEndIsPreserved()
    {
        // Wall at 0 mm, Wall at 1000 mm, Grid at 4000 mm: the trailing edge segment is exactly 3000 mm and stays.
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1000, 20, isGrid: false),
            Face(4000, 30, isGrid: true),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void RemovedEdgeGridTrimsLineToKeptFace(double direction)
    {
        // Грань оси 0 снята: начало линии уходит к 100 - 100 = 0, конец (дальше последней грани) не трогается.
        var witnesses = new[] { Face(0, 10, isGrid: true), Face(100, 20), Face(2000, 30) };
        var line = direction > 0
            ? new DimLine(XYZ.BasisX, XYZ.BasisY, TestUnits.Mm(-500), TestUnits.Mm(2500), 0, [])
            : new DimLine(XYZ.BasisX.Negate(), XYZ.BasisY.Negate(), TestUnits.Mm(-2500), TestUnits.Mm(500), 0, []);

        DimLine trimmed = PlanGridRemoval.TrimToKeptWitnesses(line, XYZ.BasisX, witnesses, [1, 2]);

        double startMm = direction > 0 ? UnitManager.FootToMm(trimmed.AlongMin) : -UnitManager.FootToMm(trimmed.AlongMax);
        double endMm = direction > 0 ? UnitManager.FootToMm(trimmed.AlongMax) : -UnitManager.FootToMm(trimmed.AlongMin);
        Assert.Equal(0, startMm, 6);
        Assert.Equal(2500, endMm, 6);
    }

    [Fact]
    public void InteriorRemovalKeepsLineSpan()
    {
        var witnesses = new[] { Face(0, 10), Face(100, 20, isGrid: true), Face(2000, 30) };
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, TestUnits.Mm(-500), TestUnits.Mm(2500), 0, []);

        DimLine trimmed = PlanGridRemoval.TrimToKeptWitnesses(line, XYZ.BasisX, witnesses, [0, 2]);

        Assert.Equal(line.AlongMin, trimmed.AlongMin);
        Assert.Equal(line.AlongMax, trimmed.AlongMax);
    }

    [Fact]
    public void InteriorGridWithShortLeftSegmentIsRemoved()
    {
        // Wall at 0 mm, Grid at 100 mm (internal, 0..100 < ~152 mm), Wall at 2000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: true),
            Face(2000, 30, isGrid: false),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedId = removed.HostId);

        Assert.Equal([0, 2], kept);
        Assert.Equal(20L, removedId);
    }

    [Fact]
    public void InteriorGridWithShortRightSegmentIsRemoved()
    {
        // Wall at 0 mm, Grid at 1900 mm (internal, 1900..2000 < ~152 mm), Wall at 2000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1900, 20, isGrid: true),
            Face(2000, 30, isGrid: false),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedId = removed.HostId);

        Assert.Equal([0, 2], kept);
        Assert.Equal(20L, removedId);
    }

    [Fact]
    public void InteriorGridWithLongSegmentsOnBothSidesIsPreserved()
    {
        // Wall at 0 mm, Grid at 1500 mm (internal, 1500 > ~152 mm on both sides), Wall at 3000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1500, 20, isGrid: true),
            Face(3000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void TwoInteriorGridsFirstShortRemovedSecondBecomesLongAndIsPreserved()
    {
        // Wall at 0 mm, Grid 1 at 100 mm (short left 100), Grid 2 at 1500 mm, Wall at 3000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: true),
            Face(1500, 30, isGrid: true),
            Face(3000, 40, isGrid: false),
        };

        var removedIds = new List<long>();
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedIds.Add(removed.HostId));

        Assert.Single(removedIds);
        Assert.Equal(20L, removedIds[0]);
        Assert.Equal([0, 2, 3], kept);
    }

    [Fact]
    public void InteriorAuxiliaryFaceWithShortSegmentIsRemoved()
    {
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Brickwork),
            Face(100, 20, weight: BoundaryWeight.Auxiliary),
            Face(2000, 30, weight: BoundaryWeight.Brickwork),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedId = removed.HostId);

        Assert.Equal([0, 2], kept);
        Assert.Equal(20L, removedId);
    }

    [Fact]
    public void BothFacesOfInteriorAuxiliaryWallAreRemovedTogether()
    {
        // Brickwork 0, Auxiliary wall 200 mm thick at 1000..1200, Brickwork 3000
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Brickwork),
            Face(1000, 20, weight: BoundaryWeight.Auxiliary),
            Face(1100, 20, weight: BoundaryWeight.Auxiliary),
            Face(3000, 30, weight: BoundaryWeight.Brickwork),
        };

        var removedIds = new List<long>();
        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            (removed, _) => removedIds.Add(removed.HostId));

        Assert.Equal([0, 3], kept);
        Assert.Equal([20L], removedIds);
    }

    [Fact]
    public void OnlyAuxiliaryFacesOfElementAreRemoved()
    {
        // Один элемент 20: грань Auxiliary 1000 и грань Brickwork 1100. Снимается только грань Auxiliary.
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Brickwork),
            Face(1000, 20, weight: BoundaryWeight.Auxiliary),
            Face(1100, 20, weight: BoundaryWeight.Brickwork),
            Face(3000, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses, _ => DummyLabelWidthFt, new LabelPoint(1, 0), new LabelPoint(0, 1), null);

        Assert.Equal([0, 2, 3], kept);
    }

    [Fact]
    public void AuxiliaryWallWithFaceAtChainEndKeepsBothFaces()
    {
        var witnesses = new[]
        {
            Face(0, 20, weight: BoundaryWeight.Auxiliary),
            Face(100, 20, weight: BoundaryWeight.Auxiliary),
            Face(2000, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void CoplanarOuterLayerAtStartKeepsInnerFaceOfAuxiliaryCrossingWall()
    {
        var witnesses = new[]
        {
            Face(-125, 6303073, weight: BoundaryWeight.Auxiliary),
            Face(0, 26637, isGrid: true, weight: BoundaryWeight.Auxiliary),
            Face(125, 6263543, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(2225, 6276799, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(500),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 2, 3], kept);
    }

    [Fact]
    public void CoplanarOuterLayerAtEndKeepsInnerFaceOfAuxiliaryCrossingWallEvenBeforeGridRemoval()
    {
        var witnesses = new[]
        {
            Face(11000, 6159305, weight: BoundaryWeight.Brickwork),
            Face(14125, 6262375, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(14250, 5114025, isGrid: true, weight: BoundaryWeight.Auxiliary),
            Face(14375, 6302892, weight: BoundaryWeight.Auxiliary),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(500),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 3], kept);
    }

    [Fact]
    public void BrickworkLiningAdjacentToAuxiliaryCrossingWallKeepsInnerFace()
    {
        var witnesses = new[]
        {
            Face(27, 6293177, weight: BoundaryWeight.Brickwork),
            Face(127, 6293177, weight: BoundaryWeight.Brickwork),
            Face(377, 6157843, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(927, 6548151, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(500),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2, 3], kept);
    }

    [Fact]
    public void InteriorAuxiliaryWallWithBothFacesStillRemovedWhenThicknessSet()
    {
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Brickwork),
            Face(1000, 20, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(1250, 20, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(3000, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(500),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 3], kept);
    }

    [Fact]
    public void InteriorAuxiliaryWall250MmFromEdgeWallStillRemovedWhenBothFacesPresent()
    {
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Auxiliary),
            Face(250, 20, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(500, 20, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(3000, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(500),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 3], kept);
    }

    [Fact]
    public void ShortEdgeGridOutsideAuxiliaryWallIsRemovedFirstAndKeepsBothEdgeWallFaces()
    {
        var witnesses = new[]
        {
            Face(-250, 10, isGrid: true, weight: BoundaryWeight.Auxiliary),
            Face(-125, 20, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(125, 20, weight: BoundaryWeight.Auxiliary) with { ThicknessMm = 250 },
            Face(2225, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => TestUnits.Mm(500),
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([1, 2, 3], kept);
    }

    [Fact]
    public void InteriorBrickworkFaceWithShortSegmentIsPreserved()
    {
        var witnesses = new[]
        {
            Face(0, 10, weight: BoundaryWeight.Auxiliary),
            Face(100, 20, weight: BoundaryWeight.Brickwork),
            Face(2000, 30, weight: BoundaryWeight.Brickwork),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void ChainWithNoGridsRemainsUnchanged()
    {
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: false),
            Face(2000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void TwoFacesChainRemainsUnchanged()
    {
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: true),
        };

        int[] kept = PlanGridRemoval.FilterShortAuxiliaryIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1], kept);
    }

    [Fact]
    public void MultipleLinesTrimmedInListDoesNotThrowInvalidOperationException()
    {
        var witnesses = new[] { Face(0, 10, isGrid: true), Face(100, 20), Face(2000, 30) };
        var line1 = new DimLine(XYZ.BasisX, XYZ.BasisY, TestUnits.Mm(-500), TestUnits.Mm(2500), 0, []);
        var line2 = new DimLine(XYZ.BasisX, XYZ.BasisY, TestUnits.Mm(-500), TestUnits.Mm(2500), 0, []);
        var lines = new List<DimLine> { line1, line2 };

        for (int i = 0; i < lines.Count; i++)
        {
            lines[i] = PlanGridRemoval.TrimToKeptWitnesses(lines[i], XYZ.BasisX, witnesses, [1, 2]);
        }

        Assert.Equal(0, UnitManager.FootToMm(lines[0].AlongMin), 6);
        Assert.Equal(0, UnitManager.FootToMm(lines[1].AlongMin), 6);
    }


    private static WitnessFact Face(double alongMm, long hostId, bool isGrid = false, BoundaryWeight weight = BoundaryWeight.Invisible) =>
        new(alongMm, -100, 100, hostId, isGrid ? WitnessHost.Grid : WitnessHost.Crossing) { Weight = weight };
}
