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

            var matchedLinearIds = new HashSet<ElementId>(1000);
            var perimeter = new List<Element>(1000);

            foreach (Footprint footprint in footprints)
            {
                switch (footprint.Kind)
                {
                    case FootprintKind.Linear when IsSegmentOutside(footprint, grid) && matchedLinearIds.Add(footprint.Element.Id):
                        perimeter.Add(footprint.Element);
                        break;

                    case FootprintKind.Box when IsBoxOutside(footprint, grid):
                        perimeter.Add(footprint.Element);
                        break;
                }
            }

            logger?.LogInformation(
                "Perimeter collector: ({LinearMatched} linear elements), grid {Cols}x{Rows}",
                matchedLinearIds.Count, grid.Cols, grid.Rows);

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

        foreach (Footprint fp in footprints)
        {
            if (fp.Kind == FootprintKind.Box)
            {
                minX = Math.Min(minX, fp.Start.X);
                minY = Math.Min(minY, fp.Start.Y);
                maxX = Math.Max(maxX, fp.End.X);
                maxY = Math.Max(maxY, fp.End.Y);
            }
            else
            {
                minX = Math.Min(minX, Math.Min(fp.Start.X, fp.End.X) - fp.HalfWidth);
                minY = Math.Min(minY, Math.Min(fp.Start.Y, fp.End.Y) - fp.HalfWidth);
                maxX = Math.Max(maxX, Math.Max(fp.Start.X, fp.End.X) + fp.HalfWidth);
                maxY = Math.Max(maxY, Math.Max(fp.Start.Y, fp.End.Y) + fp.HalfWidth);
            }
        }

        var grid = GridFloodFill.Build(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        foreach (Footprint fp in footprints)
        {
            if (fp.Kind == FootprintKind.Box)
            {
                grid.MarkBoxOccupied(fp.Start, fp.End);
            }
            else
            {
                grid.MarkRectOccupied(fp.Start, fp.End, fp.HalfWidth);
            }
        }

        grid.RunFloodFill();
        return grid;
    }

    private static IEnumerable<ProbePair> ProbePoints(Footprint fp, GridFloodFill grid)
    {
        double dx = fp.End.X - fp.Start.X;
        double dy = fp.End.Y - fp.Start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));

        if (length < 1e-9)
        {
            yield break;
        }

        double off = grid.StampHalfWidth(fp.HalfWidth) + grid.CellSize;
        double nx = -dy / length * off;
        double ny = dx / length * off;
        int samples = Math.Max(1, (int)(length / grid.CellSize));

        for (int k = 0; k < samples; k++)
        {
            double t = (k + 0.5) / samples;
            double px = fp.Start.X + (dx * t);
            double py = fp.Start.Y + (dy * t);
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
            switch (element)
            {
                case Wall wall:
                    AddWallFootprints(wall, footprints);
                    break;

                case FamilyInstance { SuperComponent: null, Location: LocationPoint } familyInstance:
                    AddFamilyInstanceBoxFootprint(familyInstance, footprints);
                    break;

                case Element { Location: LocationCurve { Curve: Curve curve } } linearElement:
                    AddTessellated(linearElement, curve, halfWidth: 0, footprints);
                    break;
            }
        }

        return footprints.Exists(f => f.Kind is FootprintKind.Linear or FootprintKind.Box);
    }

    private static void AddWallFootprints(Wall wall, List<Footprint> footprints)
    {
        if (wall.Location is LocationCurve { Curve: Curve curve })
        {
            AddTessellated(wall, curve, wall.Width * 0.5, footprints);
        }
    }

    private static void AddFamilyInstanceBoxFootprint(FamilyInstance familyInstance, List<Footprint> footprints)
    {
        BoundingBoxXYZ? bbox = familyInstance.get_BoundingBox(null);

        if (bbox is not null)
        {
            footprints.Add(Footprint.Box(
                familyInstance,
                new XYZ(bbox.Min.X, bbox.Min.Y, 0),
                new XYZ(bbox.Max.X, bbox.Max.Y, 0)));
        }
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
        public static Footprint Linear(Element element, XYZ start, XYZ end, double halfWidth) => new(element, start, end, halfWidth, FootprintKind.Linear);

        public static Footprint Box(Element element, XYZ min, XYZ max) => new(element, min, max, 0, FootprintKind.Box);
    }

    private sealed record ProbePair(double Px, double Py, double Mx, double My);
}
