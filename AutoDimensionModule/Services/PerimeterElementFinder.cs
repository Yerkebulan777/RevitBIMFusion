using AutoDimensionModule.Core;
using GeometryUtils;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(1000);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterGridCellMm);
    private static readonly double _columnHalfWidth = UnitManager.MmToFoot(150);
    private static readonly double _minFacadeLength = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterMinFacadeLengthMm);
    private const double _minFacadeRatio = PlanDimensionThresholds.PerimeterFacadeRatio;

    private sealed record Footprint(Element Element, XYZ Start, XYZ End, double HalfWidth);

    private sealed record FacadeEvidence(double Plus, double Minus, double Axis);

    private sealed record FloodClassificationResult(
        HashSet<ElementId> Candidates,
        HashSet<ElementId> AnyOutside,
        int AbsoluteRejected,
        int RatioRejected);

    /// <summary>
    /// Отбирает периметр flood-primary (пороги экспозиции), подтверждает недоэкспонированные
    /// стены внешним topology-контуром и возвращает grid/topology для размеров и debug-контура.
    /// </summary>
    public static PerimeterFindResult FindPerimeterElements(IList<Element> elements, ILogger? logger)
    {
        if (!TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
            return new PerimeterFindResult([], null, null);
        }

        GridFloodFill grid = BuildGrid(footprints, _gridCellSize);
        FloodClassificationResult flood = CollectFloodCandidates(footprints, grid);
        HashSet<ElementId> candidates = [.. flood.Candidates];
        List<TopologyInputSegment> topologyInputs = BuildTopologyInputs(footprints, flood.Candidates);
        TopologyBuildResult? topology = BuildTopology(topologyInputs, grid);
        var anyOutsideByRawId = flood.AnyOutside.ToDictionary(GetRawElementId);
        var topologyConfirmedIds = new List<long>();

        foreach (long sourceId in topology?.ExteriorCycle?.Edges
                     .Select(static edge => edge.Segment.SourceId)
                     .Distinct() ?? [])
        {
            if (anyOutsideByRawId.TryGetValue(sourceId, out ElementId? elementId) && candidates.Add(elementId))
            {
                topologyConfirmedIds.Add(sourceId);
            }
        }

        topologyConfirmedIds.Sort();
        List<Element> perimeter = [.. elements.Where(element => candidates.Contains(element.Id))];
        int floodCandidateWalls = elements.Count(element =>
            element is Wall && flood.Candidates.Contains(element.Id));
        int sourceWalls = topologyInputs
            .Select(static input => input.Segment.SourceId)
            .Distinct()
            .Count();
        int exteriorWalls = topology?.ExteriorCycle?.Edges
            .Select(static edge => edge.Segment.SourceId)
            .Distinct()
            .Count() ?? 0;

        logger?.LogDebug(
            "Perimeter classification: selected={Selected}, absoluteRejected={AbsoluteRejected}, ratioRejected={RatioRejected}, topologyConfirmed=[{TopologyConfirmedIds}]",
            candidates.Count,
            flood.AbsoluteRejected,
            flood.RatioRejected,
            string.Join(", ", topologyConfirmedIds));

        logger?.LogInformation(
            "Perimeter collector: elements={MatchedCount}, floodWalls={FloodWalls}, sourceWalls={SourceWalls}, exteriorWalls={ExteriorWalls}, segments={Segments}, grid={Cols}x{Rows}",
            perimeter.Count,
            floodCandidateWalls,
            sourceWalls,
            exteriorWalls,
            topologyInputs.Count,
            grid.Cols,
            grid.Rows);

        return new PerimeterFindResult(perimeter, grid, topology);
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

    /// <summary>
    /// Периметр по flood-fill: растр не зависит от формы плана и не требует замкнутого кольца осей.
    /// </summary>
    private static FloodClassificationResult CollectFloodCandidates(IReadOnlyList<Footprint> footprints, GridFloodFill grid)
    {
        var candidates = new HashSet<ElementId>();
        var anyOutside = new HashSet<ElementId>();
        var evidence = new Dictionary<ElementId, FacadeEvidence>();

        foreach (Footprint footprint in footprints)
        {
            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double axis = Math.Sqrt((dx * dx) + (dy * dy));

            // Точечная колонна / вырожденный след — без длины оси; достаточно любой наружной пробы.
            if (axis < 1e-9)
            {
                if (grid.IsSegmentOutside(footprint.Start, footprint.End, footprint.HalfWidth))
                {
                    candidates.Add(footprint.Element.Id);
                    anyOutside.Add(footprint.Element.Id);
                }

                continue;
            }

            (double plus, double minus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
            evidence.TryGetValue(footprint.Element.Id, out FacadeEvidence? total);
            evidence[footprint.Element.Id] = new FacadeEvidence(
                (total?.Plus ?? 0) + plus,
                (total?.Minus ?? 0) + minus,
                (total?.Axis ?? 0) + axis);
        }

        int absoluteRejected = 0;
        int ratioRejected = 0;
        foreach (KeyValuePair<ElementId, FacadeEvidence> pair in evidence)
        {
            double outside = Math.Max(pair.Value.Plus, pair.Value.Minus);

            if (outside > 0)
            {
                anyOutside.Add(pair.Key);
            }

            if (IsExposedEnough(outside, pair.Value.Axis))
            {
                candidates.Add(pair.Key);
            }
            else if (outside < Math.Min(_minFacadeLength, pair.Value.Axis))
            {
                absoluteRejected++;
            }
            else
            {
                ratioRejected++;
            }
        }

        return new FloodClassificationResult(candidates, anyOutside, absoluteRejected, ratioRejected);
    }

    /// <summary>
    /// Наружу должна смотреть одна сторона на заметной длине: целиком, если ось короче 500 мм;
    /// иначе ≥500 мм И ≥PerimeterFacadeRatio доли оси.
    /// </summary>
    private static bool IsExposedEnough(double outside, double extent)
    {
        if (extent <= _minFacadeLength)
        {
            return outside >= extent;
        }

        return outside >= _minFacadeLength && outside >= extent * _minFacadeRatio;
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

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

}
