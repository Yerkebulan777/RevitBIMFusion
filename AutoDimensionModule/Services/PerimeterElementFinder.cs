using AutoDimensionModule.Core;
using GeometryUtils;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterGridMarginMm);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterGridCellMm);
    private static readonly double _minFacadeLength = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterMinFacadeLengthMm);
    private const double _minFacadeRatio = PlanDimensionThresholds.PerimeterFacadeRatio;

    /// <summary>
    /// След элемента. Для стен/кривых — отрезок оси + полу-толщина.
    /// Для колонны (IsColumnBox) — сторона BBox; тело штампуется BoxMin/BoxMax.
    /// </summary>
    private sealed record Footprint(
        Element Element,
        XYZ Start,
        XYZ End,
        double HalfWidth,
        bool IsColumnBox = false,
        XYZ? BoxMin = null,
        XYZ? BoxMax = null);

    private sealed record FacadeEvidence(double Plus, double Minus, double Axis);

    private sealed record FloodClassificationResult(
        HashSet<ElementId> Candidates,
        HashSet<ElementId> AnyOutside,
        int AbsoluteRejected,
        int RatioRejected,
        int ColumnRejected);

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
            "Perimeter classification: selected={Selected}, absoluteRejected={AbsoluteRejected}, ratioRejected={RatioRejected}, columnRejected={ColumnRejected}, topologyConfirmed=[{TopologyConfirmedIds}]",
            candidates.Count,
            flood.AbsoluteRejected,
            flood.RatioRejected,
            flood.ColumnRejected,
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

        // Колонны штампуем с pad=CellSize: голый BBox уже реальных сечений (часто < ячейки)
        // оставлял щели к стенам → flood протекал внутрь (регрессия после перехода с точечной
        // капсулы StampHalfWidth≥CellSize). Отбор колонн по сторонам BBox от этого не слабеет.
        double columnStampPad = cellSize;

        foreach (Footprint fp in footprints)
        {
            if (fp.IsColumnBox && fp.BoxMin is not null && fp.BoxMax is not null)
            {
                minX = Math.Min(minX, fp.BoxMin.X - columnStampPad);
                minY = Math.Min(minY, fp.BoxMin.Y - columnStampPad);
                maxX = Math.Max(maxX, fp.BoxMax.X + columnStampPad);
                maxY = Math.Max(maxY, fp.BoxMax.Y + columnStampPad);
            }
            else
            {
                minX = Math.Min(minX, Math.Min(fp.Start.X, fp.End.X) - fp.HalfWidth);
                minY = Math.Min(minY, Math.Min(fp.Start.Y, fp.End.Y) - fp.HalfWidth);
                maxX = Math.Max(maxX, Math.Max(fp.Start.X, fp.End.X) + fp.HalfWidth);
                maxY = Math.Max(maxY, Math.Max(fp.Start.Y, fp.End.Y) + fp.HalfWidth);
            }
        }

        var grid = GridFloodFill.Build(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, _margin);
        var stampedColumns = new HashSet<ElementId>();

        foreach (Footprint fp in footprints)
        {
            if (fp.IsColumnBox && fp.BoxMin is not null && fp.BoxMax is not null)
            {
                if (!stampedColumns.Add(fp.Element.Id))
                {
                    continue;
                }

                grid.MarkFilledRect(
                    new XYZ(fp.BoxMin.X - columnStampPad, fp.BoxMin.Y - columnStampPad, 0),
                    new XYZ(fp.BoxMax.X + columnStampPad, fp.BoxMax.Y + columnStampPad, 0));
            }
            else
            {
                grid.MarkRectOccupied(fp.Start, fp.End, fp.HalfWidth);
            }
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
        var columnIds = new HashSet<ElementId>();

        foreach (Footprint footprint in footprints)
        {
            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double axis = Math.Sqrt((dx * dx) + (dy * dy));

            // Колонна: стороны BBox смотрят в разные стороны света — не суммировать.
            // Фасадная/угловая открыта наружу хотя бы одной стороной целиком (IsExposedEnough).
            if (footprint.IsColumnBox)
            {
                columnIds.Add(footprint.Element.Id);

                if (axis < 1e-9)
                {
                    continue;
                }

                (double plus, double minus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
                double sideOutside = Math.Max(plus, minus);

                if (sideOutside > 0)
                {
                    anyOutside.Add(footprint.Element.Id);
                }

                if (IsExposedEnough(sideOutside, axis))
                {
                    candidates.Add(footprint.Element.Id);
                }

                continue;
            }

            if (axis < 1e-9)
            {
                continue;
            }

            (double wallPlus, double wallMinus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
            evidence.TryGetValue(footprint.Element.Id, out FacadeEvidence? total);
            evidence[footprint.Element.Id] = new FacadeEvidence(
                (total?.Plus ?? 0) + wallPlus,
                (total?.Minus ?? 0) + wallMinus,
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

        int columnRejected = columnIds.Count(id => !candidates.Contains(id));
        return new FloodClassificationResult(candidates, anyOutside, absoluteRejected, ratioRejected, columnRejected);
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
                    AddFamilyInstanceBoxFootprint(familyInstance, footprints);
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

    /// <summary>
    /// Колонна → 4 стороны BoundingBox + заполненное тело. План 2D, Z игнорируется.
    /// BBox null → колонна пропускается.
    /// </summary>
    private static void AddFamilyInstanceBoxFootprint(FamilyInstance familyInstance, List<Footprint> footprints)
    {
        BoundingBoxXYZ? bbox = familyInstance.get_BoundingBox(null);
        if (bbox is null)
        {
            return;
        }

        XYZ min = bbox.Min;
        XYZ max = bbox.Max;
        XYZ a = new(min.X, min.Y, min.Z);
        XYZ b = new(max.X, min.Y, min.Z);
        XYZ c = new(max.X, max.Y, min.Z);
        XYZ d = new(min.X, max.Y, min.Z);
        double halfY = (max.Y - min.Y) * 0.5;
        double halfX = (max.X - min.X) * 0.5;

        footprints.Add(new Footprint(familyInstance, a, b, halfY, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, b, c, halfX, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, c, d, halfY, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, d, a, halfX, IsColumnBox: true, BoxMin: min, BoxMax: max));
    }

    internal static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

}
