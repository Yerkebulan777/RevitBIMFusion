using AutoDimensionModule.Core;
using AutoDimensionTopology;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(1000);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(300);
    private static readonly double _columnHalfWidth = UnitManager.MmToFoot(150);

    private sealed record Footprint(Element Element, XYZ Start, XYZ End, double HalfWidth);

    /// <summary>Строит outside-grid и topology, затем возвращает стены выбранного внешнего цикла.</summary>
    public static PerimeterFindResult FindPerimeterElements(IList<Element> elements, ILogger? logger)
    {
        if (!TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
            return new PerimeterFindResult([], null, null, 0, 0, 0);
        }

        GridFloodFill grid = BuildGrid(footprints, _gridCellSize);
        HashSet<ElementId> floodCandidates = CollectFloodCandidates(footprints, grid);
        List<TopologyInputSegment> topologyInputs = BuildTopologyInputs(footprints, floodCandidates);
        TopologyBuildResult? topology = BuildTopology(topologyInputs, grid);
        List<Element> perimeter = SelectPerimeterElements(elements, floodCandidates, topology);
        int floodCandidateWalls = CountCandidateWalls(elements, floodCandidates);
        int sourceWalls = topologyInputs
            .Select(static input => input.Segment.SourceId)
            .Distinct()
            .Count();
        int exteriorWalls = topology?.ExteriorCycle?.Edges
            .Select(static edge => edge.Segment.SourceId)
            .Distinct()
            .Count() ?? 0;

        logger?.LogInformation(
            "Perimeter collector: elements={MatchedCount}, floodWalls={FloodWalls}, sourceWalls={SourceWalls}, exteriorWalls={ExteriorWalls}, segments={Segments}, grid={Cols}x{Rows}",
            perimeter.Count,
            floodCandidateWalls,
            sourceWalls,
            exteriorWalls,
            topologyInputs.Count,
            grid.Cols,
            grid.Rows);

        return new PerimeterFindResult(
            perimeter,
            grid,
            topology,
            floodCandidateWalls,
            sourceWalls,
            topologyInputs.Count);
    }


    private static GridFloodFill BuildGrid(List<Footprint> footprints, double cellSize)
    {
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;

        foreach (Footprint fp in footprints)
        {
            minX = Math.Min(minX, Math.Min(fp.Start.X, fp.End.X) - fp.HalfWidth);
            minY = Math.Min(minY, Math.Min(fp.Start.Y, fp.End.Y) - fp.HalfWidth);
            maxX = Math.Max(maxX, Math.Max(fp.Start.X, fp.End.X) + fp.HalfWidth);
            maxY = Math.Max(maxY, Math.Max(fp.Start.Y, fp.End.Y) + fp.HalfWidth);
        }

        var grid = GridFloodFill.Build(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, _margin);

        foreach (Footprint fp in footprints)
        {
            grid.MarkRectOccupied(fp.Start, fp.End, fp.HalfWidth);
        }

        grid.RunFloodFill();
        return grid;
    }

    private static HashSet<ElementId> CollectFloodCandidates(IReadOnlyList<Footprint> footprints, GridFloodFill grid)
    {
        var candidates = new HashSet<ElementId>();

        foreach (Footprint footprint in footprints)
        {
            if (!candidates.Contains(footprint.Element.Id) && IsSegmentOutside(footprint, grid))
            {
                candidates.Add(footprint.Element.Id);
            }
        }

        return candidates;
    }

    private static List<TopologyInputSegment> BuildTopologyInputs(IReadOnlyList<Footprint> footprints, HashSet<ElementId> floodCandidates)
    {
        var inputs = new List<TopologyInputSegment>();

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall wall)
            {
                continue;
            }

            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;

            if ((dx * dx) + (dy * dy) < 1e-18)
            {
                continue;
            }

            var segment = new TopologySegment(
                GetRawElementId(wall.Id),
                new TopologyPoint(footprint.Start.X, footprint.Start.Y),
                new TopologyPoint(footprint.End.X, footprint.End.Y),
                new TopologyPoint(-dy, dx),
                footprint.HalfWidth);
            inputs.Add(new TopologyInputSegment(segment, floodCandidates.Contains(wall.Id)));
        }

        return inputs;
    }

    private static TopologyBuildResult? BuildTopology(IReadOnlyList<TopologyInputSegment> inputs, GridFloodFill grid)
    {
        if (inputs.Count < 3)
        {
            return null;
        }

        var options = new TopologyBuildOptions(
            UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm),
            UnitManager.MmToFoot(PlanDimensionThresholds.ContourGapBridgeMm),
            grid.CellSize);
        return TopologyBuilder.Build(
            inputs,
            options,
            (point, normal, halfWidth) =>
            {
                double offset = grid.ProbeOffset(halfWidth);
                double x = point.X + (normal.X * offset);
                double y = point.Y + (normal.Y * offset);
                return grid.IsOutside(x, y);
            });
    }

    private static List<Element> SelectPerimeterElements(IList<Element> elements, HashSet<ElementId> floodCandidates, TopologyBuildResult? topology)
    {
        HashSet<long>? exteriorWallIds = topology?.ExteriorCycle is null
            ? null
            : [.. topology.ExteriorCycle.Edges.Select(static edge => edge.Segment.SourceId)];
        var perimeter = new List<Element>();

        foreach (Element element in elements)
        {
            bool selected = element is Wall wall && exteriorWallIds is not null
                ? exteriorWallIds.Contains(GetRawElementId(wall.Id))
                : floodCandidates.Contains(element.Id);

            if (selected)
            {
                perimeter.Add(element);
            }
        }

        return perimeter;
    }

    private static int CountCandidateWalls(IEnumerable<Element> elements, HashSet<ElementId> floodCandidates)
    {
        int count = 0;

        foreach (Element element in elements)
        {
            if (element is Wall && floodCandidates.Contains(element.Id))
            {
                count++;
            }
        }

        return count;
    }

    private static bool TryCollectGeometry(IList<Element> elements, out List<Footprint> footprints)
    {
        footprints = [];

        foreach (Element element in elements)
        {
            switch (element)
            {
                case Wall wall:
                    AddWallFootprints(wall, footprints);
                    break;

                case Element { Location: LocationCurve { Curve: Curve curve } } curveElement:
                    AddTessellated(curveElement, curve, halfWidth: 0, footprints);
                    break;

                case FamilyInstance { SuperComponent: null, Location: LocationPoint } familyInstance:
                    AddFamilyInstancePointFootprint(familyInstance, footprints, _columnHalfWidth);
                    break;
            }
        }

        return footprints.Count > 0;
    }

    private static void AddWallFootprints(Wall wall, List<Footprint> footprints)
    {
        if (wall.Location is LocationCurve { Curve: Curve curve })
        {
            AddTessellated(wall, curve, wall.Width * 0.5, footprints);
        }
    }

    private static void AddTessellated(Element element, Curve curve, double halfWidth, List<Footprint> footprints)
    {
        IList<XYZ> points = curve.Tessellate();

        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            footprints.Add(new Footprint(element, points[idx], points[idx + 1], halfWidth));
        }
    }

    private static void AddFamilyInstancePointFootprint(FamilyInstance familyInstance, List<Footprint> footprints, double halfWidth)
    {
        if (familyInstance.Location is LocationPoint { Point: XYZ point })
        {
            footprints.Add(new Footprint(familyInstance, point, point, halfWidth));
        }
    }

    private static bool IsSegmentOutside(Footprint fp, GridFloodFill grid)
    {
        double dx = fp.End.X - fp.Start.X;
        double dy = fp.End.Y - fp.Start.Y;
        double lengthSq = (dx * dx) + (dy * dy);

        double off = grid.ProbeOffset(fp.HalfWidth);

        if (lengthSq < 1e-18)
        {
            double cx = fp.Start.X;
            double cy = fp.Start.Y;

            return grid.IsOutside(cx + off, cy)
                || grid.IsOutside(cx - off, cy)
                || grid.IsOutside(cx, cy + off)
                || grid.IsOutside(cx, cy - off);
        }

        double length = Math.Sqrt(lengthSq);
        double nx = -dy / length * off;
        double ny = dx / length * off;
        int samples = Math.Max(1, (int)(length / grid.CellSize));
        double startX = fp.Start.X;
        double startY = fp.Start.Y;

        for (int k = 0; k < samples; k++)
        {
            double t = (k + 0.5) / samples;
            double px = startX + (dx * t);
            double py = startY + (dy * t);

            if (grid.IsOutside(px + nx, py + ny) || grid.IsOutside(px - nx, py - ny))
            {
                return true;
            }
        }

        return false;
    }

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

}
