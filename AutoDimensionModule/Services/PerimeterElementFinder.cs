using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterElementFinder
{
    private static double Margin => UnitManager.MmToFoot(DimensionThresholds.PerimeterGridMarginMm);
    private static double GridCellSize => UnitManager.MmToFoot(DimensionThresholds.PerimeterGridCellMm);
    private static double MinFacadeLength => UnitManager.MmToFoot(DimensionThresholds.PerimeterMinFacadeLengthMm);
    private static double InteriorGap => UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);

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

        GridFloodFill grid = BuildFacadeGrid(footprints, GridCellSize, cutZ);
        HashSet<ElementId> candidates = CollectFloodCandidates(footprints, grid);
        HashSet<ElementId> floodCandidates = [.. candidates];
        IReadOnlyList<PerimeterFacadePack.Capsule> capsules = ToCapsules(footprints, cutZ);
        ExpandFacadePack(capsules, candidates);
        IReadOnlyList<WallContourSourceSegment> wallSegments = CollectWallContourSegments(footprints, capsules, candidates, grid, cutZ);
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments = CollectColumnAxisSegments(elements, candidates, cutZ);
        LogWallSelection(elements, footprints, grid, floodCandidates, candidates, wallSegments);

        return ([.. candidates], wallSegments, columnAxisSegments, grid);
    }

    // A wall id missing from every line was not in the view's element set.
    private static void LogWallSelection(
        IList<Element> elements,
        IReadOnlyList<Footprint> footprints,
        GridFloodFill grid,
        HashSet<ElementId> floodCandidates,
        HashSet<ElementId> candidates,
        IReadOnlyList<WallContourSourceSegment> wallSegments)
    {
        if (!DimLineJournal.IsDebugEnabled(DimStep.Contour))
        {
            return;
        }

        Log("finder walls in view " + elements.OfType<Wall>().Count());
        Log("finder thin " + Ids(elements.OfType<Wall>().Where(BoundaryWeightResolver.IsThinWall).Select(static wall => wall.Id)));
        Log("finder pack " + Ids(candidates.Where(id => !floodCandidates.Contains(id))));

        var outside = new Dictionary<ElementId, (double Plus, double Minus, double Axis)>();
        foreach (Footprint footprint in footprints)
        {
            if (footprint.IsColumnBox || candidates.Contains(footprint.Element.Id))
            {
                continue;
            }

            (double plus, double minus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
            _ = outside.TryGetValue(footprint.Element.Id, out (double Plus, double Minus, double Axis) total);
            outside[footprint.Element.Id] = (total.Plus + plus, total.Minus + minus, total.Axis + footprint.Start.DistanceTo(footprint.End));
        }

        Log("finder not-exposed " + Ids(outside.Where(static pair => pair.Value.Plus + pair.Value.Minus <= 0).Select(static pair => pair.Key)));
        foreach (KeyValuePair<ElementId, (double Plus, double Minus, double Axis)> pair in outside.Where(static pair => pair.Value.Plus + pair.Value.Minus > 0))
        {
            Log("finder partly-exposed " + ElementIdHelper.GetRaw(pair.Key)
                + " outside +" + UnitManager.FootToMm(pair.Value.Plus, 0) + "/-" + UnitManager.FootToMm(pair.Value.Minus, 0)
                + " of " + UnitManager.FootToMm(pair.Value.Axis, 0) + " mm, need " + DimensionThresholds.PerimeterMinFacadeLengthMm);
        }

        HashSet<long> segmentIds = [.. wallSegments.Select(static segment => segment.SourceId)];
        Log("finder no-segment " + Ids(footprints
            .Where(footprint => footprint.Element is Wall && candidates.Contains(footprint.Element.Id)
                && !segmentIds.Contains(ElementIdHelper.GetRaw(footprint.Element.Id)))
            .Select(static footprint => footprint.Element.Id)));

        static string Ids(IEnumerable<ElementId> ids) => string.Join(",", ids.Select(ElementIdHelper.GetRaw).Distinct().OrderBy(static id => id));

        static void Log(string line) => DimLineJournal.LogStageMessage(DimLineStyles.Contour, line);
    }

    private static GridFloodFill BuildFacadeGrid(List<Footprint> footprints, double cellSize, double cutZ)
    {
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;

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
        var grid = GridFloodFill.Build(gridMin, gridMax, cellSize, Margin);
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

    private static HashSet<ElementId> CollectFloodCandidates(IReadOnlyList<Footprint> footprints, GridFloodFill grid)
    {
        var candidates = new HashSet<ElementId>();
        var evidence = new Dictionary<ElementId, (double Plus, double Minus, double Axis)>();

        foreach (Footprint footprint in footprints)
        {
            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double axis = Math.Sqrt((dx * dx) + (dy * dy));
            if (axis < 1e-9)
            {
                continue;
            }

            if (footprint.IsColumnBox)
            {
                (double plus, double minus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
                double sideOutside = Math.Max(plus, minus);

                if (IsExposedEnough(sideOutside, axis))
                {
                    _ = candidates.Add(footprint.Element.Id);
                }

                continue;
            }

            (double wallPlus, double wallMinus) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
            _ = evidence.TryGetValue(footprint.Element.Id, out (double Plus, double Minus, double Axis) total);
            evidence[footprint.Element.Id] = (
                total.Plus + wallPlus,
                total.Minus + wallMinus,
                total.Axis + axis);
        }

        foreach (KeyValuePair<ElementId, (double Plus, double Minus, double Axis)> pair in evidence)
        {
            (double plus, double minus, double axis) = pair.Value;
            if (IsExposedEnough(plus, axis) || IsExposedEnough(minus, axis))
            {
                _ = candidates.Add(pair.Key);
            }
        }

        return candidates;
    }

    private static void ExpandFacadePack(IReadOnlyList<PerimeterFacadePack.Capsule> capsules, HashSet<ElementId> candidates)
    {
        HashSet<long> exposedRaw = [.. candidates.Select(ElementIdHelper.GetRaw)];
        foreach ((long id, _) in PerimeterFacadePack.CollectTouching(capsules, exposedRaw, GridCellSize))
        {
            _ = candidates.Add(ElementIdHelper.Create(id));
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

    private static bool IsExposedEnough(double outside, double extent) => outside >= Math.Min(MinFacadeLength, extent);

    private static IReadOnlyList<WallContourSourceSegment> CollectWallContourSegments(IReadOnlyList<Footprint> footprints, IReadOnlyList<PerimeterFacadePack.Capsule> capsules, HashSet<ElementId> perimeterIds, GridFloodFill grid, double cutZ)
    {
        var segments = new List<WallContourSourceSegment>();
        HashSet<long> packRaw = [.. perimeterIds.Select(ElementIdHelper.GetRaw)];

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall || !perimeterIds.Contains(footprint.Element.Id))
            {
                continue;
            }

            if (!TryPlanarAxis(footprint.Start, footprint.End, cutZ, out XYZ start, out XYZ end, out XYZ direction, out double length))
            {
                continue;
            }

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
                intervals = PerimeterFacadePack.CalculateCoveredLength(self, capsules, packRaw, GridCellSize);
            }

            if (!OutsideIntervalMerge.HasLargeInteriorGap(intervals, length, InteriorGap))
            {
                segments.Add(new WallContourSourceSegment(
                    ElementIdHelper.GetRaw(footprint.Element.Id), start, end, direction, footprint.HalfWidth * 2));
                continue;
            }

            foreach ((double from, double to) in intervals)
            {
                if (to - from < MinFacadeLength)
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
        if (!cache.TryGetValue(symbol.Id, out SymbolPlanExtents? cached))
        {
            cached = ComputeSymbolPlanExtents(symbol);
            cache[symbol.Id] = cached;
        }

        extents = cached.GetValueOrDefault();
        return cached.HasValue;
    }

    private static SymbolPlanExtents? ComputeSymbolPlanExtents(FamilySymbol symbol)
    {
        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        bool any = false;

        using var options = new Options { DetailLevel = ViewDetailLevel.Medium, ComputeReferences = false };
        using GeometryElement? geometry = symbol.get_Geometry(options);
        if (geometry is null)
        {
            return null;
        }

        foreach (GeometryObject obj in geometry)
        {
            AccumulateSymbolPlanExtents(obj, ref minX, ref maxX, ref minY, ref maxY, ref any);
        }

        return any ? new SymbolPlanExtents(minX, maxX, minY, maxY) : null;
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
                case Wall wall when BoundaryWeightResolver.IsThinWall(wall):
                    break;

                case Wall { Location: LocationCurve { Curve: Curve wallCurve } } wall:
                    AddTessellated(wall, wallCurve, wall.Width * 0.5, cutZ, footprints);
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

