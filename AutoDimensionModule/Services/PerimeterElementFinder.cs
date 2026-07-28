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
        if (TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            double cellSize = UnitManager.MmToFoot(GridMm);

            GridFloodFill grid = BuildGrid(footprints, cellSize);

            var perimeter = new List<Element>(1000);
            var matchedLinearIds = new HashSet<ElementId>();
            int boxMatched = 0;

            foreach (Footprint f in footprints)
            {
                switch (f.Kind)
                {
                    case FootprintKind.Linear when IsSegmentOutside(f, grid) && matchedLinearIds.Add(f.Element.Id):
                        perimeter.Add(f.Element);
                        break;

                    case FootprintKind.Box when IsBoxOutside(f, grid):
                        perimeter.Add(f.Element);
                        boxMatched++;
                        break;
                }
            }

            int linearSegmentCount = footprints.Count(f => f.Kind == FootprintKind.Linear);
            int linearElementCount = footprints
                .Where(f => f.Kind == FootprintKind.Linear)
                .Select(f => f.Element.Id)
                .Distinct()
                .Count();
            int boxCount = footprints.Count(f => f.Kind == FootprintKind.Box);

            logger?.LogInformation(
                "Perimeter collector: ({LinearMatched}/{LinearElementCount} linear elements, {LinearSegmentCount} segments, {BoxMatched}/{BoxCount} boxes), grid {Cols}x{Rows}",
                matchedLinearIds.Count, linearElementCount, linearSegmentCount, boxMatched, boxCount, grid.Cols, grid.Rows);

            return perimeter;
        }

        logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
        return [];
    }

    private static GridFloodFill BuildGrid(List<Footprint> footprints, double cellSize)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

        double margin = UnitManager.MmToFoot(MarginMm);

        foreach (Footprint f in footprints)
        {
            if (f.Kind == FootprintKind.Box)
            {
                minX = Math.Min(minX, f.Start.X);
                minY = Math.Min(minY, f.Start.Y);
                maxX = Math.Max(maxX, f.End.X);
                maxY = Math.Max(maxY, f.End.Y);
            }
            else
            {
                minX = Math.Min(minX, Math.Min(f.Start.X, f.End.X) - f.HalfWidth);
                minY = Math.Min(minY, Math.Min(f.Start.Y, f.End.Y) - f.HalfWidth);
                maxX = Math.Max(maxX, Math.Max(f.Start.X, f.End.X) + f.HalfWidth);
                maxY = Math.Max(maxY, Math.Max(f.Start.Y, f.End.Y) + f.HalfWidth);
            }
        }

        var grid = GridFloodFill.Build(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        foreach (Footprint f in footprints)
        {
            if (f.Kind == FootprintKind.Box)
            {
                grid.MarkBoxOccupied(f.Start, f.End);
            }
            else
            {
                grid.MarkRectOccupied(f.Start, f.End, f.HalfWidth);
            }
        }

        grid.RunFloodFill();
        return grid;
    }

    private static IEnumerable<ProbePair> ProbePoints(Footprint f, GridFloodFill grid)
    {
        double dx = f.End.X - f.Start.X;
        double dy = f.End.Y - f.Start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));

        if (length < 1e-9)
        {
            yield break;
        }

        double off = grid.StampHalfWidth(f.HalfWidth) + grid.CellSize;
        double nx = -dy / length * off;
        double ny = dx / length * off;
        int samples = Math.Max(1, (int)(length / grid.CellSize));

        for (int k = 0; k < samples; k++)
        {
            double t = (k + 0.5) / samples;
            double px = f.Start.X + (dx * t);
            double py = f.Start.Y + (dy * t);
            yield return new ProbePair(px + nx, py + ny, px - nx, py - ny);
        }
    }

    private static bool IsSegmentOutside(Footprint f, GridFloodFill grid)
    {
        foreach ((double px, double py, double mx, double my) in ProbePoints(f, grid))
        {
            if (grid.IsOutside(px, py) || grid.IsOutside(mx, my))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBoxOutside(Footprint f, GridFloodFill grid)
    {
        XYZ bmin = f.Start;
        XYZ bmax = f.End;
        double cx = (bmin.X + bmax.X) * 0.5;
        double cy = (bmin.Y + bmax.Y) * 0.5;
        double halfW = (bmax.X - bmin.X) * 0.5;
        double halfH = (bmax.Y - bmin.Y) * 0.5;
        double off = ((halfW + halfH) * 0.5) + grid.CellSize;

        return grid.IsOutside(cx + off, cy) ||
               grid.IsOutside(cx - off, cy) ||
               grid.IsOutside(cx, cy + off) ||
               grid.IsOutside(cx, cy - off);
    }

    private static bool TryCollectGeometry(FilteredElementCollector collector, out List<Footprint> footprints)
    {
        footprints = [];

        foreach (Element element in collector)
        {
            switch (element.Location)
            {
                case LocationCurve { Curve: Line line } when element is Wall wall:
                    footprints.Add(Footprint.Linear(element, line.GetEndPoint(0), line.GetEndPoint(1), wall.Width * 0.5));
                    break;

                case LocationCurve { Curve: Curve curve } when element is Wall wall:
                    AddTessellated(element, curve, wall.Width * 0.5, footprints);
                    break;

                case LocationCurve { Curve: Line line }:
                    footprints.Add(Footprint.Linear(element, line.GetEndPoint(0), line.GetEndPoint(1), 0));
                    break;

                case LocationCurve { Curve: Curve curve }:
                    AddTessellated(element, curve, 0, footprints);
                    break;

                case LocationPoint when element is FamilyInstance famInstance && famInstance.SuperComponent is null:
                    BoundingBoxXYZ? bbox = famInstance.get_BoundingBox(null);
                    if (bbox is not null)
                    {
                        footprints.Add(Footprint.Box(
                            element,
                            new XYZ(bbox.Min.X, bbox.Min.Y, 0),
                            new XYZ(bbox.Max.X, bbox.Max.Y, 0)));
                    }

                    break;
            }
        }

        return footprints.Exists(f => f.Kind is FootprintKind.Linear or FootprintKind.Box);
    }

    private static void AddTessellated(Element element, Curve curve, double halfWidth, List<Footprint> footprints)
    {
        IList<XYZ> points = curve.Tessellate();

        for (int i = 0; i < points.Count - 1; i++)
        {
            footprints.Add(Footprint.Linear(element, points[i], points[i + 1], halfWidth));
        }
    }

    private enum FootprintKind
    {
        Linear,
        Box,
    }

    private sealed record Footprint(Element Element, XYZ Start, XYZ End, double HalfWidth, FootprintKind Kind)
    {
        public static Footprint Linear(Element element, XYZ start, XYZ end, double halfWidth) =>
            new(element, start, end, halfWidth, FootprintKind.Linear);

        public static Footprint Box(Element element, XYZ min, XYZ max) =>
            new(element, min, max, 0, FootprintKind.Box);
    }

    private sealed record ProbePair(double Px, double Py, double Mx, double My);
}
