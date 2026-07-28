using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(1000);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(150);
    private static readonly double _columnHalfWidth = UnitManager.MmToFoot(150);

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        if (TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            GridFloodFill grid = BuildGrid(footprints, _gridCellSize);

            var matchedElementIds = new HashSet<ElementId>(1000);

            var perimeter = new List<Element>(1000);

            foreach (Footprint footprint in footprints)
            {
                if (IsSegmentOutside(footprint, grid) && matchedElementIds.Add(footprint.Element.Id))
                {
                    perimeter.Add(footprint.Element);
                }
            }

            logger?.LogInformation("Perimeter collector: ({MatchedCount} elements), grid {Cols}x{Rows}", matchedElementIds.Count, grid.Cols, grid.Rows);

            return perimeter;
        }

        logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
        return [];
    }

    private static GridFloodFill BuildGrid(List<Footprint> footprints, double cellSize)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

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

        for (int i = 0; i < points.Count - 1; i++)
        {
            footprints.Add(new Footprint(element, points[i], points[i + 1], halfWidth));
        }
    }

    private static void AddFamilyInstancePointFootprint(FamilyInstance familyInstance, List<Footprint> footprints, double halfWidth)
    {
        if (familyInstance.Location is LocationPoint { Point: XYZ point })
        {

            footprints.Add(new Footprint(familyInstance, point, point, halfWidth));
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

    private static IEnumerable<ProbePair> ProbePoints(Footprint fp, GridFloodFill grid)
    {
        double dx = fp.End.X - fp.Start.X;
        double dy = fp.End.Y - fp.Start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        double off = grid.StampHalfWidth(fp.HalfWidth) + grid.CellSize;

        if (length < 1e-9)
        {
            double cx = fp.Start.X;
            double cy = fp.Start.Y;
            yield return new ProbePair(cx + off, cy, cx - off, cy);
            yield return new ProbePair(cx, cy + off, cx, cy - off);
            yield break;
        }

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


    private sealed record Footprint(Element Element, XYZ Start, XYZ End, double HalfWidth);

    private sealed record ProbePair(double Px, double Py, double Mx, double My);



}
