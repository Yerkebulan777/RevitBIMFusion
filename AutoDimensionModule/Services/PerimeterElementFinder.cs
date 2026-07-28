using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

/// <summary>Наружный периметр через grid + flood-fill «снаружи» (любая форма здания).</summary>
public static class PerimeterElementFinder
{
    // Шаг меньше минимальной толщины стены/фрейминга — иначе растр «съедает» тонкую оболочку.
    private const double GridMm = 150.0;
    private const double MarginMm = 1000.0;
    private static readonly ElementId _roomSeparationCategoryId = BuiltInCategory.OST_RoomSeparationLines.ToElementId();

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<WallInfo> walls = [];
        List<ElementBox> boxes = [];
        List<SealSegment> sealOnlySegments = [];

        CollectGeometry(elements, walls, boxes, sealOnlySegments);

        if (walls.Count == 0 && boxes.Count == 0)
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
            else if (logger is not null && logger.IsEnabled(LogLevel.Debug))
            {
                LogSkippedWall(w, grid, logger);
            }
        }

        int boxMatched = ClassifyBoxes(boxes, grid, perimeter);

        if (logger is not null)
        {
            StringBuilder sb = new StringBuilder()
                .Append("Perimeter elements: ")
                .Append(perimeter.Count)
                .Append(" (")
                .Append(wallMatched)
                .Append('/')
                .Append(walls.Count)
                .Append(" walls, ")
                .Append(boxMatched)
                .Append('/')
                .Append(boxes.Count)
                .Append(" boxes, ")
                .Append(sealOnlySegments.Count)
                .Append(" seal-only segments), grid ")
                .Append(grid.Cols)
                .Append('x')
                .Append(grid.Rows);

            logger.LogInformation(sb.ToString());
        }

        return perimeter;
    }

    // Seal-only сегменты (дуги/сплайны) только запечатывают растр — в классификации не участвуют.
    private static GridFloodFill BuildGrid(List<WallInfo> walls, List<ElementBox> boxes, List<SealSegment> sealOnlySegments, double cellSize)
    {
        IEnumerable<SealSegment> segments = walls.Select(w => new SealSegment(w.Start, w.End, w.HalfWidth)).Concat(sealOnlySegments);

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

        foreach ((XYZ? s, XYZ? e, double hw) in segments)
        {
            minX = Math.Min(minX, Math.Min(s.X, e.X) - hw);
            minY = Math.Min(minY, Math.Min(s.Y, e.Y) - hw);
            maxX = Math.Max(maxX, Math.Max(s.X, e.X) + hw);
            maxY = Math.Max(maxY, Math.Max(s.Y, e.Y) + hw);
        }

        foreach ((Element _, XYZ? bmin, XYZ? bmax) in boxes)
        {
            minX = Math.Min(minX, bmin.X);
            minY = Math.Min(minY, bmin.Y);
            maxX = Math.Max(maxX, bmax.X);
            maxY = Math.Max(maxY, bmax.Y);
        }

        double margin = UnitManager.MmToFoot(MarginMm);
        var grid = GridFloodFill.Build(
            new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        foreach ((XYZ? s, XYZ? e, double hw) in segments)
        {
            grid.MarkRectOccupied(s, e, hw);
        }

        foreach ((Element _, XYZ? bmin, XYZ? bmax) in boxes)
        {
            grid.MarkBoxOccupied(bmin, bmax);
        }

        grid.RunFloodFill();
        return grid;
    }

    // Нормаль к оси, не Wall.Orientation: без flip-state и работает для фрейминга.
    // Смещение = StampHalfWidth + ячейка — проба за собственным футпринтом стены.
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

    // Периметр iff хотя бы одна проба «снаружи»; внутренняя перегородка обеими сторонами в комнаты.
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
        foreach ((Element? element, XYZ? bmin, XYZ? bmax) in boxes)
        {
            double cx = (bmin.X + bmax.X) * 0.5;
            double cy = (bmin.Y + bmax.Y) * 0.5;
            double off = ((((bmax.X - bmin.X) * 0.5) + ((bmax.Y - bmin.Y) * 0.5)) * 0.5) + grid.CellSize;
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

    // Те же пробы, что IsWallOutside — иначе лог покажет не ту ячейку.
    private static void LogSkippedWall(WallInfo w, GridFloodFill grid, ILogger logger)
    {
        StringBuilder sb = new StringBuilder(150)
            .Append("Non-perimeter wall ")
            .Append(w.Element.Id)
            .Append(" at (")
            .Append(w.Start.X.ToString("F2"))
            .Append(',')
            .Append(w.Start.Y.ToString("F2"))
            .Append(")-(")
            .Append(w.End.X.ToString("F2"))
            .Append(',')
            .Append(w.End.Y.ToString("F2"))
            .Append(") hw=")
            .Append(w.HalfWidth.ToString("F3"));

        bool hasProbes = false;
        foreach ((double px, double py, double mx, double my) in ProbePoints(w, grid))
        {
            _ = sb.Append(" probe+(")
              .Append(px.ToString("F2"))
              .Append(',')
              .Append(py.ToString("F2"))
              .Append(")=")
              .Append(grid.CellStatus(px, py))
              .Append(" probe-(")
              .Append(mx.ToString("F2"))
              .Append(',')
              .Append(my.ToString("F2"))
              .Append(")=")
              .Append(grid.CellStatus(mx, my));
            hasProbes = true;
            break;
        }

        if (!hasProbes)
        {
            _ = sb.Append(" (zero-length axis)");
        }

        _ = sb.Append(": no probe outside");
        logger.LogDebug(sb.ToString());
    }

    // Без фильтра по толщине/форме: «фасад/не фасад» решает только классификатор.
    private static void CollectGeometry(
        FilteredElementCollector elements,
        List<WallInfo> walls,
        List<ElementBox> boxes,
        List<SealSegment> sealOnlySegments)
    {
        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve when element is Wall wall:
                    double halfWidth = wall.Width * 0.5;
                    if (locationCurve.Curve is Line line)
                    {
                        walls.Add(new WallInfo(element, line.GetEndPoint(0), line.GetEndPoint(1), halfWidth));
                    }
                    else
                    {
                        AddTessellatedSegments(locationCurve.Curve, halfWidth, sealOnlySegments);
                    }

                    break;

                case LocationCurve when element.Category?.Id == _roomSeparationCategoryId:
                    // Room separation — не в grid и не в периметр.
                    break;

                case LocationCurve locationCurve when locationCurve.Curve is Line framingLine:
                    // Фрейминг в классификацию (halfWidth=0), без GetSideFaces — не dimensionится.
                    walls.Add(new WallInfo(element, framingLine.GetEndPoint(0), framingLine.GetEndPoint(1), 0));
                    break;

                case LocationCurve locationCurve:
                    AddTessellatedSegments(locationCurve.Curve, 0, sealOnlySegments);
                    break;

                case LocationPoint when element is FamilyInstance { SuperComponent: null } fi:
                    // Nested shared (болты/пластины внутри колонны) иначе попадают как «Общие модели».
                    BoundingBoxXYZ? bbox = fi.get_BoundingBox(null);
                    if (bbox is not null)
                    {
                        boxes.Add(new ElementBox(element, new XYZ(bbox.Min.X, bbox.Min.Y, 0), new XYZ(bbox.Max.X, bbox.Max.Y, 0)));
                    }

                    break;
            }
        }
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
