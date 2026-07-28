using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private const double GridMm = 150.0;
    private const double MarginMm = 1000.0;

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<WallInfo> walls = [];
        List<ElementBox> boxes = [];
        List<SealSegment> sealOnlySegments = [];

        if (!TryCollectGeometry(elements, walls, boxes, sealOnlySegments))
        {
            logger?.LogInformation("Perimeter elements: 0 (no geometry collected)");
            return [];
        }

        double cellSize = UnitManager.MmToFoot(GridMm);
        GridFloodFill grid = BuildGrid(walls, boxes, sealOnlySegments, cellSize);

        int wallMatched = 0;
        List<Element> perimeter = [];

        foreach (WallInfo w in walls)
        {
            if (IsWallOutside(w, grid))
            {
                perimeter.Add(w.Element);
                wallMatched++;
            }
            else if (logger?.IsEnabled(LogLevel.Debug) == true)
            {
                LogSkippedWall(w, grid, logger);
            }
        }

        int boxMatched = ClassifyBoxes(boxes, grid, perimeter);

        logger?.LogInformation(
            "Perimeter elements: {Count} ({WallMatched}/{WallCount} walls, {BoxMatched}/{BoxCount} boxes, {SealCount} seal-only segments), grid {Cols}x{Rows}",
            perimeter.Count, wallMatched, walls.Count, boxMatched, boxes.Count, sealOnlySegments.Count, grid.Cols, grid.Rows);

        return perimeter;
    }

    private static GridFloodFill BuildGrid(List<WallInfo> walls, List<ElementBox> boxes, List<SealSegment> sealOnlySegments, double cellSize)
    {
        IEnumerable<SealSegment> segments = walls.Select(w => new SealSegment(w.Start, w.End, w.HalfWidth)).Concat(sealOnlySegments);

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

        foreach ((XYZ s, XYZ e, double hw) in segments)
        {
            minX = Math.Min(minX, Math.Min(s.X, e.X) - hw);
            minY = Math.Min(minY, Math.Min(s.Y, e.Y) - hw);
            maxX = Math.Max(maxX, Math.Max(s.X, e.X) + hw);
            maxY = Math.Max(maxY, Math.Max(s.Y, e.Y) + hw);
        }

        foreach ((Element _, XYZ bmin, XYZ bmax) in boxes)
        {
            minX = Math.Min(minX, bmin.X);
            minY = Math.Min(minY, bmin.Y);
            maxX = Math.Max(maxX, bmax.X);
            maxY = Math.Max(maxY, bmax.Y);
        }

        double margin = UnitManager.MmToFoot(MarginMm);
        var grid = GridFloodFill.Build(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        foreach ((XYZ s, XYZ e, double hw) in segments)
        {
            grid.MarkRectOccupied(s, e, hw);
        }

        foreach ((Element _, XYZ bmin, XYZ bmax) in boxes)
        {
            grid.MarkBoxOccupied(bmin, bmax);
        }

        grid.RunFloodFill();
        return grid;
    }

    private static IEnumerable<ProbePair> ProbePoints(WallInfo w, GridFloodFill grid)
    {
        double dx = w.End.X - w.Start.X;
        double dy = w.End.Y - w.Start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));

        if (length < 1e-9)
        {
            yield break;
        }

        double off = grid.StampHalfWidth(w.HalfWidth) + grid.CellSize;
        double nx = -dy / length * off;
        double ny = dx / length * off;
        int samples = Math.Max(1, (int)(length / grid.CellSize));

        for (int k = 0; k < samples; k++)
        {
            double t = (k + 0.5) / samples;
            double px = w.Start.X + (dx * t);
            double py = w.Start.Y + (dy * t);
            yield return new ProbePair(px + nx, py + ny, px - nx, py - ny);
        }
    }

    private static bool IsWallOutside(WallInfo w, GridFloodFill grid)
    {
        foreach ((double px, double py, double mx, double my) in ProbePoints(w, grid))
        {
            if (grid.IsOutside(px, py) || grid.IsOutside(mx, my))
            {
                return true;
            }
        }

        return false;
    }

    private static int ClassifyBoxes(List<ElementBox> boxes, GridFloodFill grid, List<Element> perimeter)
    {
        int matched = 0;
        foreach ((Element element, XYZ bmin, XYZ bmax) in boxes)
        {
            double cx = (bmin.X + bmax.X) * 0.5;
            double cy = (bmin.Y + bmax.Y) * 0.5;
            double halfW = (bmax.X - bmin.X) * 0.5;
            double halfH = (bmax.Y - bmin.Y) * 0.5;
            double off = ((halfW + halfH) * 0.5) + grid.CellSize;

            if (grid.IsOutside(cx + off, cy) ||
                grid.IsOutside(cx - off, cy) ||
                grid.IsOutside(cx, cy + off) ||
                grid.IsOutside(cx, cy - off))
            {
                perimeter.Add(element);
                matched++;
            }
        }

        return matched;
    }

    private static void LogSkippedWall(WallInfo w, GridFloodFill grid, ILogger logger)
    {
        foreach ((double px, double py, double mx, double my) in ProbePoints(w, grid))
        {
            logger.LogDebug(
                "Non-perimeter wall {Id} at ({Sx:F2},{Sy:F2})-({Ex:F2},{Ey:F2}) hw={Hw:F3} probe+=({Px:F2},{Py:F2})={Ps} probe-=({Mx:F2},{My:F2})={Ms}: no probe outside",
                w.Element.Id, w.Start.X, w.Start.Y, w.End.X, w.End.Y, w.HalfWidth,
                px, py, grid.CellStatus(px, py), mx, my, grid.CellStatus(mx, my));
            return;
        }

        logger.LogDebug(
            "Non-perimeter wall {Id} at ({Sx:F2},{Sy:F2})-({Ex:F2},{Ey:F2}) hw={Hw:F3} (zero-length axis): no probe outside",
            w.Element.Id, w.Start.X, w.Start.Y, w.End.X, w.End.Y, w.HalfWidth);
    }

    private static bool TryCollectGeometry(
        FilteredElementCollector elements,
        List<WallInfo> walls,
        List<ElementBox> boxes,
        List<SealSegment> sealOnlySegments)
    {
        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve { Curve: Line line } when element is Wall wall:
                    walls.Add(new WallInfo(element, line.GetEndPoint(0), line.GetEndPoint(1), wall.Width * 0.5));
                    break;

                case LocationCurve { Curve: var curve } when element is Wall wall:
                    AddTessellatedSegments(curve, wall.Width * 0.5, sealOnlySegments);
                    break;

                case LocationCurve { Curve: Line line }:
                    walls.Add(new WallInfo(element, line.GetEndPoint(0), line.GetEndPoint(1), 0));
                    break;

                case LocationCurve { Curve: var curve }:
                    AddTessellatedSegments(curve, 0, sealOnlySegments);
                    break;

                case LocationPoint when element is FamilyInstance { SuperComponent: null } fi:
                    BoundingBoxXYZ? bbox = fi.get_BoundingBox(null);
                    if (bbox is not null)
                    {
                        boxes.Add(new ElementBox(element, new XYZ(bbox.Min.X, bbox.Min.Y, 0), new XYZ(bbox.Max.X, bbox.Max.Y, 0)));
                    }

                    break;
            }
        }

        return walls.Count > 0 || boxes.Count > 0;
    }

    private static void AddTessellatedSegments(Curve curve, double halfWidth, List<SealSegment> sealOnlySegments)
    {
        IList<XYZ> points = curve.Tessellate();
        for (int i = 0; i < points.Count - 1; i++)
        {
            sealOnlySegments.Add(new SealSegment(points[i], points[i + 1], halfWidth));
        }
    }

    private sealed record WallInfo(Element Element, XYZ Start, XYZ End, double HalfWidth);
    private sealed record ElementBox(Element Element, XYZ Min, XYZ Max);
    private sealed record SealSegment(XYZ Start, XYZ End, double HalfWidth);
    private sealed record ProbePair(double Px, double Py, double Mx, double My);
}
