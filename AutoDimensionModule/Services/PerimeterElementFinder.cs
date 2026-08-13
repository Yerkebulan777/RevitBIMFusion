using System.Text;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(DimensionThresholds.PerimeterGridMarginMm);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(DimensionThresholds.PerimeterGridCellMm);
    private static readonly double _minFacadeLength = UnitManager.MmToFoot(DimensionThresholds.PerimeterMinFacadeLengthMm);
    private static readonly double _interiorGap = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);

    private sealed record Footprint(
        Element Element,
        XYZ Start,
        XYZ End,
        double HalfWidth,
        bool IsColumnBox = false,
        XYZ? BoxMin = null,
        XYZ? BoxMax = null);

    private sealed record FacadeEvidence(double Plus, double Minus, double Axis);

    private readonly record struct SymbolPlanExtents(double MinX, double MaxX, double MinY, double MaxY);

    private sealed record FloodClassificationResult(
        HashSet<ElementId> Candidates,
        Dictionary<ElementId, int> WallOutsideSides,
        int Rejected,
        int ColumnRejected);

    public static PerimeterFindResult FindPerimeterElements(IList<Element> elements, ILogger? logger)
    {
        if (!TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            logger?.LogInformation("периметр: геометрия не собрана");
            return new PerimeterFindResult(0, [], [], null);
        }

        LogWallGeometryCoverage(elements, footprints, logger);

        GridFloodFill grid = BuildGrid(footprints, _gridCellSize);
        FloodClassificationResult flood = CollectFloodCandidates(footprints, grid, logger);
        HashSet<ElementId> candidates = flood.Candidates;
        int selectedCount = candidates.Count;
        IReadOnlyList<WallContourSourceSegment> wallSegments = CollectWallContourSegments(footprints, candidates, flood.WallOutsideSides, grid);
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments = CollectColumnAxisSegments(elements, candidates);
        LogSelectedWithoutSegments(footprints, candidates, wallSegments, logger);

        // Merge коллинеарных участков перенесён в PerimeterContour — здесь только сырые оси.
        LogFloodGrid(grid, logger);

        // Элементов — вход вида; выбрано — отобранный flood периметр; отсеяно — стены и линии
        // разделения, не прошедшие порог; колонн-отсеяно — колонны, не вошедшие в периметр.
        logger?.LogDebug(
            "периметр: элементов {Elements}, выбрано {Selected}, отсеяно {Rejected}, колонн-отсеяно {ColumnRejected}",
            elements.Count,
            selectedCount,
            flood.Rejected,
            flood.ColumnRejected);

        return new PerimeterFindResult(selectedCount, wallSegments, columnAxisSegments, grid);
    }

    private static void LogFloodGrid(GridFloodFill grid, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        (int outside, int free, int occupied, _) = grid.CountCellStates();
        int open = outside + free;
        double outsideOfOpenPercent = open > 0 ? 100.0 * outside / open : 0;

        logger.LogDebug(
            "flood: снаружи {Outside}/{Open} ({OutsidePercent:F0}%), занято {Occupied}",
            outside,
            open,
            outsideOfOpenPercent,
            occupied);
    }

    private static void LogWallGeometryCoverage(IList<Element> elements, IReadOnlyList<Footprint> footprints, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        var axisByWall = new Dictionary<ElementId, double>();
        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall wall)
            {
                continue;
            }

            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            _ = axisByWall.TryGetValue(wall.Id, out double axis);
            axisByWall[wall.Id] = axis + Math.Sqrt((dx * dx) + (dy * dy));
        }

        int skipped = 0;
        var skippedIds = new StringBuilder();

        foreach (Element element in elements)
        {
            if (element is not Wall wall)
            {
                continue;
            }

            if (axisByWall.TryGetValue(wall.Id, out double axis) && axis > 1e-9)
            {
                continue;
            }

            skipped++;
            RoomLineLog.AppendId(skippedIds, wall.Id);
        }

        RoomLineLog.LogIds(logger, "flood-skip нет оси", skipped, skippedIds);
    }

    private static void LogSelectedWithoutSegments(
        IReadOnlyList<Footprint> footprints,
        HashSet<ElementId> candidates,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        var withSegments = new HashSet<long>();
        foreach (WallContourSourceSegment segment in wallSegments)
        {
            _ = withSegments.Add(segment.SourceId);
        }

        var missing = new StringBuilder();
        var seen = new HashSet<ElementId>();
        int count = 0;

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall wall
                || !candidates.Contains(wall.Id)
                || !seen.Add(wall.Id)
                || withSegments.Contains(GetRawElementId(wall.Id)))
            {
                continue;
            }

            RoomLineLog.AppendId(missing, wall.Id);
            count++;
        }

        RoomLineLog.LogIds(
            logger,
            "flood-drop нет участка ≥" + (int)DimensionThresholds.PerimeterMinFacadeLengthMm + " мм",
            count,
            missing);
    }

    private static GridFloodFill BuildGrid(List<Footprint> footprints, double cellSize)
    {
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;

        // Колонны штампуем с pad=CellSize: иначе flood протекал внутрь через щели у колонн.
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

    private static FloodClassificationResult CollectFloodCandidates(
        IReadOnlyList<Footprint> footprints,
        GridFloodFill grid,
        ILogger? logger)
    {
        var candidates = new HashSet<ElementId>();
        var evidence = new Dictionary<ElementId, FacadeEvidence>();
        var columnIds = new HashSet<ElementId>();

        foreach (Footprint footprint in footprints)
        {
            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double axis = Math.Sqrt((dx * dx) + (dy * dy));

            // Колонна: стороны BBox смотрят в разные стороны — проверяем каждую отдельно.
            if (footprint.IsColumnBox)
            {
                _ = columnIds.Add(footprint.Element.Id);

                if (axis < 1e-9)
                {
                    continue;
                }

                (double plus, double minus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
                double sideOutside = Math.Max(plus, minus);

                if (IsExposedEnough(sideOutside, axis))
                {
                    _ = candidates.Add(footprint.Element.Id);
                }

                continue;
            }

            if (axis < 1e-9)
            {
                continue;
            }

            (double wallPlus, double wallMinus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
            _ = evidence.TryGetValue(footprint.Element.Id, out FacadeEvidence? total);
            evidence[footprint.Element.Id] = new FacadeEvidence(
                (total?.Plus ?? 0) + wallPlus,
                (total?.Minus ?? 0) + wallMinus,
                (total?.Axis ?? 0) + axis);
        }

        int rejected = 0;
        var wallOutsideSides = new Dictionary<ElementId, int>();
        var rejectedIds = new StringBuilder();
        var bothSidesIds = new StringBuilder();
        int bothSides = 0;

        foreach (KeyValuePair<ElementId, FacadeEvidence> pair in evidence)
        {
            FacadeEvidence facade = pair.Value;
            bool plusExposed = IsExposedEnough(facade.Plus, facade.Axis);
            bool minusExposed = IsExposedEnough(facade.Minus, facade.Axis);

            if (plusExposed || minusExposed)
            {
                _ = candidates.Add(pair.Key);
                wallOutsideSides[pair.Key] = facade.Plus >= facade.Minus ? 1 : -1;

                if (plusExposed && minusExposed)
                {
                    bothSides++;
                    RoomLineLog.AppendId(bothSidesIds, pair.Key);
                }
            }
            else
            {
                rejected++;
                RoomLineLog.AppendId(rejectedIds, pair.Key);
            }
        }

        var columnDrop = new StringBuilder();
        int columnRejected = 0;

        foreach (ElementId columnId in columnIds)
        {
            if (candidates.Contains(columnId))
            {
                continue;
            }

            columnRejected++;
            RoomLineLog.AppendId(columnDrop, columnId);
        }

        RoomLineLog.LogIds(logger, "flood-drop не фасад", rejected, rejectedIds);
        RoomLineLog.LogIds(logger, "flood-drop колонны", columnRejected, columnDrop);
        RoomLineLog.LogIds(logger, "flood-подозрение обе стороны", bothSides, bothSidesIds, LogLevel.Warning);

        return new FloodClassificationResult(candidates, wallOutsideSides, rejected, columnRejected);
    }

    private static bool IsExposedEnough(double outside, double extent) => outside >= Math.Min(_minFacadeLength, extent);

    private static IReadOnlyList<WallContourSourceSegment> CollectWallContourSegments(
        IReadOnlyList<Footprint> footprints,
        HashSet<ElementId> perimeterIds,
        IReadOnlyDictionary<ElementId, int> wallOutsideSides,
        GridFloodFill grid)
    {
        var segments = new List<WallContourSourceSegment>();

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall
                || !perimeterIds.Contains(footprint.Element.Id)
                || !wallOutsideSides.ContainsKey(footprint.Element.Id))
            {
                continue;
            }

            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));

            if (length < 1e-9)
            {
                continue;
            }

            var direction = new TopologyPoint(dx / length, dy / length);
            var start = new TopologyPoint(footprint.Start.X, footprint.Start.Y);
            var end = new TopologyPoint(footprint.End.X, footprint.End.Y);

            // union plus∪minus: наружная грань может быть с любой стороны.
            IReadOnlyList<(double From, double To)> intervals = grid.OutsideIntervals(footprint.Start, footprint.End, footprint.HalfWidth, sideSign: 0);

            if (!HasLargeInteriorGap(intervals, length, _interiorGap))
            {
                // Наружная полоса покрывает ось почти целиком (зазоры ≤ порога) — полная ось.
                segments.Add(new WallContourSourceSegment(GetRawElementId(footprint.Element.Id), start, end, direction));
                continue;
            }

            foreach ((double from, double to) in intervals)
            {
                if (to - from < _minFacadeLength)
                {
                    continue;
                }

                var segStart = new TopologyPoint(footprint.Start.X + (direction.X * from), footprint.Start.Y + (direction.Y * from));
                var segEnd = new TopologyPoint(footprint.Start.X + (direction.X * to), footprint.Start.Y + (direction.Y * to));
                segments.Add(new WallContourSourceSegment(GetRawElementId(footprint.Element.Id), segStart, segEnd, direction));
            }
        }

        return segments;
    }

    private static bool HasLargeInteriorGap(IReadOnlyList<(double From, double To)> intervals, double length, double gapThreshold)
    {
        if (intervals.Count == 0)
        {
            return false;
        }

        double prevEnd = 0;

        foreach ((double from, double to) in intervals)
        {
            if (from - prevEnd > gapThreshold)
            {
                return true;
            }

            prevEnd = to;
        }

        return length - prevEnd > gapThreshold;
    }

    private static IReadOnlyList<WallContourSourceSegment> CollectColumnAxisSegments(
        IList<Element> elements,
        HashSet<ElementId> perimeterIds)
    {
        var segments = new List<WallContourSourceSegment>();
        var extentsBySymbolId = new Dictionary<ElementId, SymbolPlanExtents?>();

        foreach (Element element in elements)
        {
            if (!perimeterIds.Contains(element.Id)
                || element is not FamilyInstance { SuperComponent: null, Location: LocationPoint } column)
            {
                continue;
            }

            BoundingBoxXYZ? bbox = column.get_BoundingBox(null);
            if (bbox is null)
            {
                continue;
            }

            if (!TryBuildColumnOrientedPlanAxis(column, bbox, extentsBySymbolId, out TopologyPoint start, out TopologyPoint end))
            {
                continue;
            }

            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            var direction = new TopologyPoint(dx / length, dy / length);
            segments.Add(new WallContourSourceSegment(GetRawElementId(column.Id), start, end, direction));
        }

        return segments;
    }

    private static bool TryBuildColumnOrientedPlanAxis(
        FamilyInstance column,
        BoundingBoxXYZ bbox,
        Dictionary<ElementId, SymbolPlanExtents?> extentsBySymbolId,
        out TopologyPoint start,
        out TopologyPoint end)
    {
        start = default;
        end = default;

        Transform transform = column.GetTransform();
        if (new XYZ(transform.BasisX.X, transform.BasisX.Y, 0).GetLength() <= 1e-9
            || new XYZ(transform.BasisY.X, transform.BasisY.Y, 0).GetLength() <= 1e-9)
        {
            return false;
        }

        if (!TryGetCachedSymbolPlanExtents(column.Symbol, extentsBySymbolId, out SymbolPlanExtents extents))
        {
            return false;
        }

        double extentX = extents.MaxX - extents.MinX;
        double extentY = extents.MaxY - extents.MinY;
        double maxDim = Math.Max(extentX, extentY);
        double minDim = Math.Min(extentX, extentY);

        if (minDim <= 1e-9)
        {
            return false;
        }

        if (maxDim < minDim * DimensionThresholds.ColumnAxisMinAspectRatio)
        {
            return false;
        }

        double midX = (extents.MinX + extents.MaxX) * 0.5;
        double midY = (extents.MinY + extents.MaxY) * 0.5;
        XYZ startLocal = extentX >= extentY
            ? new XYZ(extents.MinX, midY, 0)
            : new XYZ(midX, extents.MinY, 0);
        XYZ endLocal = extentX >= extentY
            ? new XYZ(extents.MaxX, midY, 0)
            : new XYZ(midX, extents.MaxY, 0);
        XYZ startWorld = transform.OfPoint(startLocal);
        XYZ endWorld = transform.OfPoint(endLocal);
        start = new TopologyPoint(startWorld.X, startWorld.Y);
        end = new TopologyPoint(endWorld.X, endWorld.Y);
        return true;
    }

    private static bool TryGetCachedSymbolPlanExtents(
        FamilySymbol symbol,
        Dictionary<ElementId, SymbolPlanExtents?> cache,
        out SymbolPlanExtents extents)
    {
        if (cache.TryGetValue(symbol.Id, out SymbolPlanExtents? cached))
        {
            if (cached is null)
            {
                extents = default;
                return false;
            }

            extents = cached.Value;
            return true;
        }

        if (!TryComputeSymbolPlanExtents(symbol, out extents))
        {
            cache[symbol.Id] = null;
            return false;
        }

        cache[symbol.Id] = extents;
        return true;
    }

    private static bool TryComputeSymbolPlanExtents(FamilySymbol symbol, out SymbolPlanExtents extents)
    {
        extents = default;
        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        bool any = false;

        using var options = new Options { DetailLevel = ViewDetailLevel.Medium, ComputeReferences = false };
        using GeometryElement? geometry = symbol.get_Geometry(options);
        if (geometry is null)
        {
            return false;
        }

        foreach (GeometryObject obj in geometry)
        {
            AccumulateSymbolPlanExtents(obj, ref minX, ref maxX, ref minY, ref maxY, ref any);
        }

        if (!any)
        {
            return false;
        }

        extents = new SymbolPlanExtents(minX, maxX, minY, maxY);
        return true;
    }

    private static void AccumulateSymbolPlanExtents(
        GeometryObject obj,
        ref double minX,
        ref double maxX,
        ref double minY,
        ref double maxY,
        ref bool any)
    {
        switch (obj)
        {
            case Solid solid when solid.Faces.Size > 0:
                AccumulateSolidPlanCorners(solid, ref minX, ref maxX, ref minY, ref maxY, ref any);
                break;

            case GeometryInstance instance:
                foreach (GeometryObject symbolObj in instance.GetSymbolGeometry())
                {
                    AccumulateSymbolPlanExtents(symbolObj, ref minX, ref maxX, ref minY, ref maxY, ref any);
                }

                break;
        }
    }

    private static void AccumulateSolidPlanCorners(
        Solid solid,
        ref double minX,
        ref double maxX,
        ref double minY,
        ref double maxY,
        ref bool any)
    {
        BoundingBoxXYZ solidBbox = solid.GetBoundingBox();
        Transform localToSymbol = solidBbox.Transform;
        XYZ min = solidBbox.Min;
        XYZ max = solidBbox.Max;

        foreach (XYZ corner in new[]
                 {
                     new XYZ(min.X, min.Y, min.Z),
                     new XYZ(max.X, min.Y, min.Z),
                     new XYZ(max.X, max.Y, min.Z),
                     new XYZ(min.X, max.Y, min.Z),
                 })
        {
            XYZ symbolPoint = localToSymbol.OfPoint(corner);
            minX = Math.Min(minX, symbolPoint.X);
            maxX = Math.Max(maxX, symbolPoint.X);
            minY = Math.Min(minY, symbolPoint.Y);
            maxY = Math.Max(maxY, symbolPoint.Y);
            any = true;
        }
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

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

}
