using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(1000);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(300);
    private static readonly double _columnHalfWidth = UnitManager.MmToFoot(150);

    private sealed record Footprint(Element Element, XYZ Start, XYZ End, double HalfWidth);

    /// <summary>Периметр по flood-fill сетке; сетка отдаётся наружу — она же задаёт сторону offset-а на шаге 1c.</summary>
    public static List<Element> FindPerimeterElements(IList<Element> elements, ILogger? logger, out GridFloodFill? grid)
    {
        grid = null;

        if (TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            grid = BuildGrid(footprints, _gridCellSize);

            var matchedElementIds = new HashSet<ElementId>();

            var perimeter = new List<Element>(1000);

            foreach (Footprint footprint in footprints)
            {
                ElementId elementId = footprint.Element.Id;
                if (!matchedElementIds.Contains(elementId))
                {
                    if (IsSegmentOutside(footprint, grid) && matchedElementIds.Add(elementId))
                    {
                        perimeter.Add(footprint.Element);
                    }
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

    private static bool IsSegmentOutside(Footprint fp, GridFloodFill grid)
    {
        double dx = fp.End.X - fp.Start.X;
        double dy = fp.End.Y - fp.Start.Y;
        double lengthSq = (dx * dx) + (dy * dy);

        double off = grid.ProbeOffset(fp.HalfWidth);

        if (lengthSq < 1e-18)
        {
            double cx = fp.Start.X;
            double cy = fp.Start.Y;

            return grid.IsOutside(cx + off, cy)
                || grid.IsOutside(cx - off, cy)
                || grid.IsOutside(cx, cy + off)
                || grid.IsOutside(cx, cy - off);
        }

        double length = Math.Sqrt(lengthSq);
        double nx = -dy / length * off;
        double ny = dx / length * off;
        int samples = Math.Max(1, (int)(length / grid.CellSize));
        double startX = fp.Start.X;
        double startY = fp.Start.Y;

        for (int k = 0; k < samples; k++)
        {
            double t = (k + 0.5) / samples;
            double px = startX + (dx * t);
            double py = startY + (dy * t);

            if (grid.IsOutside(px + nx, py + ny) || grid.IsOutside(px - nx, py - ny))
            {
                return true;
            }
        }

        return false;
    }


}
