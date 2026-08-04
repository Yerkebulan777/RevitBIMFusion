using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(DimensionThresholds.PerimeterGridMarginMm);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(DimensionThresholds.PerimeterGridCellMm);
    private static readonly double _minFacadeLength = UnitManager.MmToFoot(DimensionThresholds.PerimeterMinFacadeLengthMm);
    private const double _minFacadeRatio = DimensionThresholds.PerimeterFacadeRatio;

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

    /// <summary>XY-габарит solid'ов типа колонны в координатах символа.</summary>
    private readonly record struct SymbolPlanExtents(double MinX, double MaxX, double MinY, double MaxY);

    private sealed record FloodClassificationResult(
        HashSet<ElementId> Candidates,
        Dictionary<ElementId, int> WallOutsideSides,
        int AbsoluteRejected,
        int RatioRejected,
        int ColumnRejected);

    private enum FloodRejectReason
    {
        Absolute,
        Ratio
    }

    /// <summary>
    /// Отбирает периметр по flood-порогам, готовит осевые участки стен и оси вытянутых колонн.
    /// </summary>
    public static PerimeterFindResult FindPerimeterElements(IList<Element> elements, ILogger? logger)
    {
        if (!TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
            return new PerimeterFindResult([], [], []);
        }

        LogWallGeometryCoverage(elements, footprints, logger);

        GridFloodFill grid = BuildGrid(footprints, _gridCellSize);
        FloodClassificationResult flood = CollectFloodCandidates(footprints, grid, logger);
        HashSet<ElementId> candidates = flood.Candidates;
        List<Element> perimeter = [.. elements.Where(element => candidates.Contains(element.Id))];
        IReadOnlyList<WallContourSourceSegment> wallSegments = CollectWallContourSegments(footprints, candidates, flood.WallOutsideSides);
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments = CollectColumnAxisSegments(elements, candidates, logger);
        IReadOnlyList<WallContourSourceSegment> wallContourSegments = MergeContourSegments(wallSegments, columnAxisSegments);

        LogFloodGrid(grid, logger);

        logger?.LogDebug(
            "Perimeter classification: selected={Selected}, absoluteRejected={AbsoluteRejected}, ratioRejected={RatioRejected}, columnRejected={ColumnRejected}",
            candidates.Count,
            flood.AbsoluteRejected,
            flood.RatioRejected,
            flood.ColumnRejected);

        logger?.LogInformation("Perimeter collector: elements={Count}", perimeter.Count);

        return new PerimeterFindResult(perimeter, wallContourSegments, columnAxisSegments);
    }

    private static void LogFloodGrid(GridFloodFill grid, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        (int outside, int free, int occupied, int total) = grid.CountCellStates();
        int open = outside + free;
        double outsideOfOpenPercent = open > 0 ? 100.0 * outside / open : 0;

        logger.LogInformation(
            "Flood grid: outside={Outside}, free={Free}, occupied={Occupied}, total={Total}, outside/open={OutsidePercent:F1}%",
            outside,
            free,
            occupied,
            total,
            outsideOfOpenPercent);
    }

    /// <summary>
    /// DBG: стены из шага 0 без footprint или с нулевой осью — не попадут в flood-классификатор.
    /// </summary>
    private static void LogWallGeometryCoverage(IList<Element> elements, IReadOnlyList<Footprint> footprints, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        var axisLengthByWall = new Dictionary<ElementId, double>();

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall)
            {
                continue;
            }

            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double axis = Math.Sqrt((dx * dx) + (dy * dy));

            if (!axisLengthByWall.TryGetValue(footprint.Element.Id, out double total))
            {
                total = 0;
            }

            axisLengthByWall[footprint.Element.Id] = total + axis;
        }

        foreach (Element element in elements)
        {
            if (element is not Wall wall)
            {
                continue;
            }

            if (!axisLengthByWall.TryGetValue(wall.Id, out double axisLength))
            {
                string reason = wall.Location is LocationCurve
                    ? "LocationCurve без сегментов тесселяции"
                    : "нет LocationCurve";
                logger.LogDebug(
                    "Шаг 0/1: стена {ElementId} пропущена до flood ({Reason})",
                    GetRawElementId(wall.Id),
                    reason);
                continue;
            }

            if (axisLength <= 1e-9)
            {
                logger.LogDebug(
                    "Шаг 0/1: стена {ElementId} пропущена до flood (суммарная axis=0)",
                    GetRawElementId(wall.Id));
            }
        }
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

            // Колонна: стороны BBox смотрят в разные стороны света — не суммировать.
            // Фасадная/угловая открыта наружу хотя бы одной стороной целиком (IsExposedEnough).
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

        int absoluteRejected = 0;
        int ratioRejected = 0;
        var wallOutsideSides = new Dictionary<ElementId, int>();

        foreach (KeyValuePair<ElementId, FacadeEvidence> pair in evidence)
        {
            FacadeEvidence facade = pair.Value;
            bool plusExposed = IsExposedEnough(facade.Plus, facade.Axis);
            bool minusExposed = IsExposedEnough(facade.Minus, facade.Axis);
            double outside = Math.Max(facade.Plus, facade.Minus);

            if (plusExposed || minusExposed)
            {
                _ = candidates.Add(pair.Key);
                wallOutsideSides[pair.Key] = facade.Plus >= facade.Minus ? 1 : -1;

                if (plusExposed && minusExposed)
                {
                    logger?.LogWarning(
                        "Flood leak suspect: wall {ElementId} both sides outside (plus={Plus:F0} мм, minus={Minus:F0} мм, axis={Axis:F0} мм)",
                        GetRawElementId(pair.Key),
                        UnitManager.FootToMm(facade.Plus),
                        UnitManager.FootToMm(facade.Minus),
                        UnitManager.FootToMm(facade.Axis));
                }
            }
            else if (outside < Math.Min(_minFacadeLength, facade.Axis))
            {
                absoluteRejected++;
                LogFloodRejectedWall(pair.Key, facade, FloodRejectReason.Absolute, logger);
            }
            else
            {
                ratioRejected++;
                LogFloodRejectedWall(pair.Key, facade, FloodRejectReason.Ratio, logger);
            }
        }

        int columnRejected = columnIds.Count(id => !candidates.Contains(id));

        foreach (ElementId columnId in columnIds)
        {
            if (!candidates.Contains(columnId))
            {
                logger?.LogDebug("Flood rejected column {ElementId}: ни одна сторона BBox не прошла порог фасада", GetRawElementId(columnId));
            }
        }

        return new FloodClassificationResult(candidates, wallOutsideSides, absoluteRejected, ratioRejected, columnRejected);
    }

    /// <summary>
    /// DBG-диагностика отсечённых стен: метрики plus/minus/axis и подсказка для Г-/T-угловых,
    /// у которых одно плечо наружу, а другое уходит внутрь и «раздувает» ось без наружной длины.
    /// </summary>
    private static void LogFloodRejectedWall(ElementId wallId, FacadeEvidence facade, FloodRejectReason reason, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        double outside = Math.Max(facade.Plus, facade.Minus);
        double needAbsolute = Math.Min(_minFacadeLength, facade.Axis);
        double needRatioLength = facade.Axis * _minFacadeRatio;
        bool plusExposed = IsExposedEnough(facade.Plus, facade.Axis);
        bool minusExposed = IsExposedEnough(facade.Minus, facade.Axis);
        string reasonLabel = reason == FloodRejectReason.Absolute ? "absolute" : "ratio";

        logger.LogDebug(
            "Flood rejected wall {ElementId} ({Reason}): plus={Plus:F0} мм, minus={Minus:F0} мм, axis={Axis:F0} мм, maxOutside={Outside:F0} мм, need≥{NeedAbs:F0} мм и ≥{NeedRatio:F0} мм ({Ratio:P0} оси), plusOk={PlusOk}, minusOk={MinusOk}",
            GetRawElementId(wallId),
            reasonLabel,
            UnitManager.FootToMm(facade.Plus),
            UnitManager.FootToMm(facade.Minus),
            UnitManager.FootToMm(facade.Axis),
            UnitManager.FootToMm(outside),
            UnitManager.FootToMm(needAbsolute),
            UnitManager.FootToMm(needRatioLength),
            _minFacadeRatio,
            plusExposed,
            minusExposed);

        if (reason == FloodRejectReason.Ratio
            && outside >= _minFacadeLength
            && outside < needRatioLength)
        {
            logger.LogDebug(
                "Flood rejected wall {ElementId}: похоже на угловую Г/T — плечо наружу {Outside:F0} мм ≥ {MinFacade:F0} мм, но доля {Share:P0} оси < {Ratio:P0} (внутреннее плечо увеличивает axis)",
                GetRawElementId(wallId),
                UnitManager.FootToMm(outside),
                UnitManager.FootToMm(_minFacadeLength),
                facade.Axis > 1e-9 ? outside / facade.Axis : 0,
                _minFacadeRatio);
        }
    }

    /// <summary>
    /// Наружу должна смотреть одна сторона на заметной длине: целиком, если ось короче 500 мм;
    /// иначе ≥500 мм И ≥PerimeterFacadeRatio доли оси.
    /// </summary>
    private static bool IsExposedEnough(double outside, double extent) => extent <= _minFacadeLength ? outside >= extent : outside >= _minFacadeLength && outside >= extent * _minFacadeRatio;

    private static IReadOnlyList<WallContourSourceSegment> CollectWallContourSegments(IReadOnlyList<Footprint> footprints, HashSet<ElementId> perimeterIds, IReadOnlyDictionary<ElementId, int> wallOutsideSides)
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

            // Контур по центральной линии стены (Location / Footprint), без смещения на наружную грань.
            var start = new TopologyPoint(footprint.Start.X, footprint.Start.Y);
            var end = new TopologyPoint(footprint.End.X, footprint.End.Y);
            var direction = new TopologyPoint(dx / length, dy / length);
            segments.Add(new WallContourSourceSegment(GetRawElementId(footprint.Element.Id), start, end, direction));
        }

        return segments;
    }

    private static IReadOnlyList<WallContourSourceSegment> MergeContourSegments(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments)
    {
        if (wallSegments.Count == 0 && columnAxisSegments.Count == 0)
        {
            return [];
        }

        var combined = new List<WallContourSourceSegment>(wallSegments.Count + columnAxisSegments.Count);
        combined.AddRange(wallSegments);
        combined.AddRange(columnAxisSegments);

        // Δperp — ContourCollinearPerpMm; вдоль оси — ContourCollinearGapMm (мост через колонну).
        return WallContourSegmentMerger.MergeCollinearOverlapping(
            combined,
            UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm),
            UnitManager.MmToFoot(DimensionThresholds.ContourCollinearGapMm),
            1e-9);
    }

    /// <summary>
    /// Ось вытянутой периметральной колонны: max(local) ≥ min(local) ×
    /// <see cref="DimensionThresholds.ColumnAxisMinAspectRatio"/> по XY SymbolGeometry типа
    /// (кэш на <see cref="FamilySymbol"/> — типов обычно меньше, чем экземпляров).
    /// </summary>
    private static IReadOnlyList<WallContourSourceSegment> CollectColumnAxisSegments(
        IList<Element> elements,
        HashSet<ElementId> perimeterIds,
        ILogger? logger)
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
                logger?.LogDebug("Column axis skipped {ElementId}: BBox=null", GetRawElementId(column.Id));
                continue;
            }

            if (!TryBuildColumnOrientedPlanAxis(column, bbox, extentsBySymbolId, logger, out TopologyPoint start, out TopologyPoint end))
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

    /// <summary>
    /// Локальные размеры колонны в плане: XY-extents геометрии <see cref="FamilySymbol"/>
    /// (оси семейства = BasisX/BasisY). Проекция углов world-AABB на оси не годится:
    /// у повёрнутого прямоугольника OBB(AABB) почти квадрат и aspect ложно &lt; порога.
    /// Размеры с типа; instance-override габарита не различается.
    /// </summary>
    private static bool TryBuildColumnOrientedPlanAxis(
        FamilyInstance column,
        BoundingBoxXYZ bbox,
        Dictionary<ElementId, SymbolPlanExtents?> extentsBySymbolId,
        ILogger? logger,
        out TopologyPoint start,
        out TopologyPoint end)
    {
        start = default;
        end = default;

        Transform transform = column.GetTransform();
        if (new XYZ(transform.BasisX.X, transform.BasisX.Y, 0).GetLength() <= 1e-9
            || new XYZ(transform.BasisY.X, transform.BasisY.Y, 0).GetLength() <= 1e-9)
        {
            LogColumnAxisSkip(column.Id, bbox, logger, reason: "degenerate transform");
            return false;
        }

        if (!TryGetCachedSymbolPlanExtents(column.Symbol, extentsBySymbolId, out SymbolPlanExtents extents))
        {
            LogColumnAxisSkip(column.Id, bbox, logger, reason: "no symbol solid");
            return false;
        }

        double extentX = extents.MaxX - extents.MinX;
        double extentY = extents.MaxY - extents.MinY;
        double maxDim = Math.Max(extentX, extentY);
        double minDim = Math.Min(extentX, extentY);

        if (minDim <= 1e-9)
        {
            LogColumnAxisSkip(column.Id, bbox, logger, reason: "degenerate symbol extents");
            return false;
        }

        if (maxDim < minDim * DimensionThresholds.ColumnAxisMinAspectRatio)
        {
            LogColumnAxisSkip(column.Id, bbox, logger, reason: "aspect", maxDim, minDim);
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

    /// <summary>
    /// XY-габарит типа колонны: один <see cref="FamilySymbol.get_Geometry"/> на Symbol.Id за проход.
    /// </summary>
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

    private static void LogColumnAxisSkip(
        ElementId columnId,
        BoundingBoxXYZ bbox,
        ILogger? logger,
        string reason,
        double maxDim = 0,
        double minDim = 0)
    {
        if (logger is null)
        {
            return;
        }

        double aabbMax = UnitManager.FootToMm(Math.Max(bbox.Max.X - bbox.Min.X, bbox.Max.Y - bbox.Min.Y));
        double aabbMin = UnitManager.FootToMm(Math.Min(bbox.Max.X - bbox.Min.X, bbox.Max.Y - bbox.Min.Y));

        if (reason == "aspect")
        {
            logger.LogDebug(
                "Column axis skipped {ElementId}: aspect {Max:F0}/{Min:F0} мм < ratio {Ratio} (AABB {AabbMax:F0}×{AabbMin:F0} мм)",
                GetRawElementId(columnId),
                UnitManager.FootToMm(maxDim),
                UnitManager.FootToMm(minDim),
                DimensionThresholds.ColumnAxisMinAspectRatio,
                aabbMax,
                aabbMin);
            return;
        }

        logger.LogDebug(
            "Column axis skipped {ElementId}: {Reason} (AABB {AabbMax:F0}×{AabbMin:F0} мм)",
            GetRawElementId(columnId),
            reason,
            aabbMax,
            aabbMin);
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

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

}
