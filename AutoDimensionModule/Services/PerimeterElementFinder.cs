using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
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

    private readonly record struct SymbolPlanExtents(double MinX, double MaxX, double MinY, double MaxY);

    public static (IReadOnlyList<ElementId> ElementIds, IReadOnlyList<WallContourSourceSegment> RawWallSegments, IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments, GridFloodFill? FloodGrid) FindPerimeterElements(IList<Element> elements, double cutZ)
    {
        if (!TryCollectGeometry(elements, cutZ, out List<Footprint> footprints))
        {
            return ([], [], [], null);
        }

        GridFloodFill grid = BuildGrid(footprints, _gridCellSize, cutZ);
        (HashSet<ElementId> candidates, Dictionary<ElementId, int> wallOutsideSides) = CollectFloodCandidates(footprints, grid);
        ExpandFacadePack(footprints, candidates, wallOutsideSides, cutZ);
        IReadOnlyList<WallContourSourceSegment> wallSegments = CollectWallContourSegments(footprints, candidates, wallOutsideSides, grid, cutZ);
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments = CollectColumnAxisSegments(elements, candidates, cutZ);

        // Merge коллинеарных участков перенесён в PerimeterContour — здесь только сырые оси.
        // ElementIds — полный flood-набор (стены, колонны, разделители), не только оси контура.

        return ([.. candidates], wallSegments, columnAxisSegments, grid);
    }

    private static GridFloodFill BuildGrid(List<Footprint> footprints, double cellSize, double cutZ)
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

        XYZ gridMin = new(minX, minY, cutZ);
        XYZ gridMax = new(maxX, maxY, cutZ);
        var grid = GridFloodFill.Build(gridMin, gridMax, cellSize, _margin);
        var stampedColumns = new HashSet<ElementId>();

        foreach (Footprint fp in footprints)
        {
            if (fp.IsColumnBox && fp.BoxMin is not null && fp.BoxMax is not null)
            {
                if (!stampedColumns.Add(fp.Element.Id))
                {
                    continue;
                }

                XYZ stampMin = new(fp.BoxMin.X - columnStampPad, fp.BoxMin.Y - columnStampPad, cutZ);
                XYZ stampMax = new(fp.BoxMax.X + columnStampPad, fp.BoxMax.Y + columnStampPad, cutZ);
                grid.MarkFilledRect(stampMin, stampMax);
            }
            else
            {
                grid.MarkRectOccupied(fp.Start, fp.End, fp.HalfWidth);
            }
        }

        grid.RunFloodFill();
        return grid;
    }

    private static (HashSet<ElementId> Candidates, Dictionary<ElementId, int> WallOutsideSides) CollectFloodCandidates(
        IReadOnlyList<Footprint> footprints,
        GridFloodFill grid)
    {
        var candidates = new HashSet<ElementId>();
        var evidence = new Dictionary<ElementId, (double Plus, double Minus, double Axis)>();

        foreach (Footprint footprint in footprints)
        {
            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double axis = Math.Sqrt((dx * dx) + (dy * dy));

            // Колонна: стороны BBox смотрят в разные стороны — проверяем каждую отдельно.
            if (footprint.IsColumnBox)
            {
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
            _ = evidence.TryGetValue(footprint.Element.Id, out (double Plus, double Minus, double Axis) total);
            evidence[footprint.Element.Id] = (
                total.Plus + wallPlus,
                total.Minus + wallMinus,
                total.Axis + axis);
        }

        var wallOutsideSides = new Dictionary<ElementId, int>();

        foreach (KeyValuePair<ElementId, (double Plus, double Minus, double Axis)> pair in evidence)
        {
            (double plus, double minus, double axis) = pair.Value;
            bool plusExposed = IsExposedEnough(plus, axis);
            bool minusExposed = IsExposedEnough(minus, axis);

            if (plusExposed || minusExposed)
            {
                _ = candidates.Add(pair.Key);
                wallOutsideSides[pair.Key] = plus >= minus ? 1 : -1;
            }
        }

        return (candidates, wallOutsideSides);
    }

    // Несущая и обшивка: flood видит только наружную кожу; до N слоёв по касанию капсул.
    private static void ExpandFacadePack(
        IReadOnlyList<Footprint> footprints,
        HashSet<ElementId> candidates,
        Dictionary<ElementId, int> wallOutsideSides,
        double cutZ)
    {
        var exposedRaw = new HashSet<long>();
        foreach (ElementId id in candidates)
        {
            _ = exposedRaw.Add(ElementIdHelper.GetRaw(id));
        }

        foreach ((long id, long exposedId) in PerimeterFacadePack.CollectTouching(
                     ToCapsules(footprints, cutZ),
                     exposedRaw,
                     _gridCellSize))
        {
            ElementId elementId = ElementIdHelper.Create(id);
            if (!candidates.Add(elementId))
            {
                continue;
            }

            ElementId seedId = ElementIdHelper.Create(exposedId);
            wallOutsideSides[elementId] = wallOutsideSides.TryGetValue(seedId, out int side) ? side : 1;
        }
    }

    private static IReadOnlyList<PerimeterFacadePack.Capsule> ToCapsules(IReadOnlyList<Footprint> footprints, double cutZ)
    {
        var capsules = new List<PerimeterFacadePack.Capsule>(footprints.Count);
        foreach (Footprint footprint in footprints)
        {
            if (!TryPlanarAxis(footprint.Start, footprint.End, cutZ, out XYZ start, out _, out XYZ direction, out double length))
            {
                continue;
            }

            capsules.Add(new PerimeterFacadePack.Capsule(
                ElementIdHelper.GetRaw(footprint.Element.Id),
                start,
                direction,
                length,
                footprint.HalfWidth,
                footprint.IsColumnBox));
        }

        return capsules;
    }

    private static bool TryPlanarAxis(XYZ from, XYZ to, double cutZ, out XYZ start, out XYZ end, out XYZ direction, out double length)
    {
        start = new XYZ(from.X, from.Y, cutZ);
        end = new XYZ(to.X, to.Y, cutZ);
        XYZ delta = end - start;
        length = delta.GetLength();
        if (length < 1e-9)
        {
            direction = XYZ.Zero;
            return false;
        }

        direction = delta / length;
        return true;
    }

    private static bool IsExposedEnough(double outside, double extent) => outside >= Math.Min(_minFacadeLength, extent);

    private static IReadOnlyList<WallContourSourceSegment> CollectWallContourSegments(IReadOnlyList<Footprint> footprints, HashSet<ElementId> perimeterIds, IReadOnlyDictionary<ElementId, int> wallOutsideSides, GridFloodFill grid, double cutZ)
    {
        var segments = new List<WallContourSourceSegment>();
        IReadOnlyList<PerimeterFacadePack.Capsule> capsules = ToCapsules(footprints, cutZ);

        var packRaw = new HashSet<long>();
        foreach (ElementId id in perimeterIds)
        {
            _ = packRaw.Add(ElementIdHelper.GetRaw(id));
        }

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall
                || !perimeterIds.Contains(footprint.Element.Id)
                || !wallOutsideSides.ContainsKey(footprint.Element.Id))
            {
                continue;
            }

            if (!TryPlanarAxis(footprint.Start, footprint.End, cutZ, out XYZ start, out XYZ end, out XYZ direction, out double length))
            {
                continue;
            }

            // union plus∪minus: наружная грань может быть с любой стороны.
            IReadOnlyList<(double From, double To)> intervals =
                grid.OutsideIntervals(footprint.Start, footprint.End, footprint.HalfWidth, sideSign: 0);

            if (intervals.Count == 0)
            {
                var self = new PerimeterFacadePack.Capsule(
                    ElementIdHelper.GetRaw(footprint.Element.Id),
                    start,
                    direction,
                    length,
                    footprint.HalfWidth);
                intervals = PerimeterFacadePack.CoveredAlong(self, capsules, packRaw, _gridCellSize);
            }

            if (!OutsideIntervalMerge.HasLargeInteriorGap(intervals, length, _interiorGap))
            {
                // Наружная полоса покрывает ось почти целиком (зазоры ≤ порога) — полная ось.
                segments.Add(new WallContourSourceSegment(
                    ElementIdHelper.GetRaw(footprint.Element.Id), start, end, direction, footprint.HalfWidth * 2));
                continue;
            }

            foreach ((double from, double to) in intervals)
            {
                if (to - from < _minFacadeLength)
                {
                    continue;
                }

                XYZ segStart = start + (direction * from);
                XYZ segEnd = start + (direction * to);
                segments.Add(new WallContourSourceSegment(
                    ElementIdHelper.GetRaw(footprint.Element.Id), segStart, segEnd, direction, footprint.HalfWidth * 2));
            }
        }

        return segments;
    }

    private static IReadOnlyList<WallContourSourceSegment> CollectColumnAxisSegments(
        IList<Element> elements,
        HashSet<ElementId> perimeterIds,
        double cutZ)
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

            if (!TryBuildColumnOrientedPlanAxis(column, extentsBySymbolId, cutZ, out XYZ start, out XYZ end))
            {
                continue;
            }

            XYZ delta = end - start;
            double length = delta.GetLength();
            if (length < 1e-9)
            {
                continue;
            }

            segments.Add(new WallContourSourceSegment(ElementIdHelper.GetRaw(column.Id), start, end, delta / length));
        }

        return segments;
    }

    private static bool TryBuildColumnOrientedPlanAxis(
        FamilyInstance column,
        Dictionary<ElementId, SymbolPlanExtents?> extentsBySymbolId,
        double cutZ,
        out XYZ start,
        out XYZ end)
    {
        start = XYZ.Zero;
        end = XYZ.Zero;

        Transform transform = column.GetTransform();
        XYZ basisX = new(transform.BasisX.X, transform.BasisX.Y, 0);
        XYZ basisY = new(transform.BasisY.X, transform.BasisY.Y, 0);
        if (basisX.GetLength() <= 1e-9 || basisY.GetLength() <= 1e-9)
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
        XYZ startLocal;
        XYZ endLocal;
        if (extentX >= extentY)
        {
            startLocal = new XYZ(extents.MinX, midY, 0);
            endLocal = new XYZ(extents.MaxX, midY, 0);
        }
        else
        {
            startLocal = new XYZ(midX, extents.MinY, 0);
            endLocal = new XYZ(midX, extents.MaxY, 0);
        }
        XYZ startWorld = transform.OfPoint(startLocal);
        XYZ endWorld = transform.OfPoint(endLocal);
        start = new XYZ(startWorld.X, startWorld.Y, cutZ);
        end = new XYZ(endWorld.X, endWorld.Y, cutZ);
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

    private static bool TryCollectGeometry(IList<Element> elements, double cutZ, out List<Footprint> footprints)
    {
        footprints = [];

        foreach (Element element in elements)
        {
            switch (element)
            {
                case Wall wall:
                    AddWallFootprints(wall, cutZ, footprints);
                    break;

                case Element { Location: LocationCurve { Curve: Curve curve } } curveElement:
                    AddTessellated(curveElement, curve, halfWidth: 0, cutZ, footprints);
                    break;

                case FamilyInstance { SuperComponent: null, Location: LocationPoint } familyInstance:
                    AddFamilyInstanceBoxFootprint(familyInstance, cutZ, footprints);
                    break;
            }
        }

        return footprints.Count > 0;
    }

    private static void AddWallFootprints(Wall wall, double cutZ, List<Footprint> footprints)
    {
        if (wall.Location is LocationCurve { Curve: Curve curve })
        {
            AddTessellated(wall, curve, wall.Width * 0.5, cutZ, footprints);
        }
    }

    private static void AddTessellated(Element element, Curve curve, double halfWidth, double cutZ, List<Footprint> footprints)
    {
        foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(curve, minSegmentLength: 0))
        {
            XYZ cutStart = new(start.X, start.Y, cutZ);
            XYZ cutEnd = new(end.X, end.Y, cutZ);
            footprints.Add(new Footprint(element, cutStart, cutEnd, halfWidth));
        }
    }

    private static void AddFamilyInstanceBoxFootprint(FamilyInstance familyInstance, double cutZ, List<Footprint> footprints)
    {
        BoundingBoxXYZ? bbox = familyInstance.get_BoundingBox(null);
        if (bbox is null)
        {
            return;
        }

        XYZ min = bbox.Min;
        XYZ max = bbox.Max;
        XYZ a = new(min.X, min.Y, cutZ);
        XYZ b = new(max.X, min.Y, cutZ);
        XYZ c = new(max.X, max.Y, cutZ);
        XYZ d = new(min.X, max.Y, cutZ);
        double halfY = (max.Y - min.Y) * 0.5;
        double halfX = (max.X - min.X) * 0.5;

        footprints.Add(new Footprint(familyInstance, a, b, halfY, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, b, c, halfX, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, c, d, halfY, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, d, a, halfX, IsColumnBox: true, BoxMin: min, BoxMax: max));
    }
}

