using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Находит элементы наружного периметра через grid + flood-fill «снаружи».
/// Периметрная стена: пространство за её наружной гранью соединяется с бесконечным «снаружи»
/// (достижимо flood-fill с границы сетки). Внутренняя перегородка открывается в замкнутую
/// комнату — недостижима. Не зависит от формы здания (L/балкон/двор). Заменяет точечный hull,
/// который либо зигзагал (мусор), либо сглаживал вогнутости.</summary>
public static class PerimeterElementFinder
{
    private const double GridMm = 150.0;  // шаг сетки (меньше, чем минимальная толщина стены/фрейминга, чтобы не «съедало» стену)
    private const double MarginMm = 1000.0; // отступ сетки (достаточно, чтобы flood-fill «снаружи» не упёрся в стену/фрейминг)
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

        logger?.LogInformation(
            "Perimeter elements: {Perimeter} ({WallMatched}/{Walls} walls, {BoxMatched}/{Boxes} boxes, {SealOnly} seal-only segments), grid {Cols}x{Rows}",
            perimeter.Count, wallMatched, walls.Count, boxMatched, boxes.Count, sealOnlySegments.Count, grid.Cols, grid.Rows);

        return perimeter;
    }

    /// <summary>Строит grid: bbox футпринтов → занятость стен/боксов/seal-only сегментов → flood-fill.
    /// seal-only сегменты (дуговые/сплайновые стены и каркас — тесселлированные в отрезки) только
    /// запечатывают растр; в классификации (<see cref="IsWallOutside"/>) не участвуют.</summary>
    private static GridFloodFill BuildGrid(List<WallInfo> walls, List<ElementBox> boxes, List<SealSegment> sealOnlySegments, double cellSize)
    {
        IEnumerable<SealSegment> segments =
            walls.Select(w => new SealSegment(w.Start, w.End, w.HalfWidth)).Concat(sealOnlySegments);

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var (s, e, hw) in segments)
        {
            minX = Math.Min(minX, Math.Min(s.X, e.X) - hw);
            minY = Math.Min(minY, Math.Min(s.Y, e.Y) - hw);
            maxX = Math.Max(maxX, Math.Max(s.X, e.X) + hw);
            maxY = Math.Max(maxY, Math.Max(s.Y, e.Y) + hw);
        }

        foreach (var (_, bmin, bmax) in boxes)
        {
            minX = Math.Min(minX, bmin.X);
            minY = Math.Min(minY, bmin.Y);
            maxX = Math.Max(maxX, bmax.X);
            maxY = Math.Max(maxY, bmax.Y);
        }

        double margin = UnitManager.MmToFoot(MarginMm);
        var grid = GridFloodFill.Build(
            new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        foreach (var (s, e, hw) in segments)
        {
            grid.MarkRectOccupied(s, e, hw);
        }

        foreach (var (_, bmin, bmax) in boxes)
        {
            grid.MarkBoxOccupied(bmin, bmax);
        }

        grid.RunFloodFill();
        return grid;
    }

    /// <summary>Единственный владелец probe-геометрии: пары точек по обе стороны оси, шаг = ячейка,
    /// по всей длине — перегородка/эркер/колонна посередине фасада больше не «съедает» стену.
    /// Стороны — нормаль к оси, а не <c>Wall.Orientation</c>: тот же результат, но без flip-state
    /// (в Revit ненадёжен) и работает для фрейминга. Смещение спрошено у самого растра
    /// (<see cref="GridFloodFill.StampHalfWidth"/> + ячейка) → проба гарантированно за футпринтом стены.</summary>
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

    /// <summary>Стена = периметр iff хотя бы одна проба «снаружи»; на явном фасаде это первая же.
    /// Внутренняя перегородка обеими сторонами открывается в комнаты → корректно не ловится.</summary>
    private static bool IsWallOutside(WallInfo w, GridFloodFill grid)
    {
        foreach (var (px, py, mx, my) in ProbePoints(w, grid))
        {
            if (grid.IsOutside(px, py) || grid.IsOutside(mx, my))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Колонна/фрейминг = периметр если ячейка сразу за bbox «снаружи» (хотя бы с одной стороны).</summary>
    private static int ClassifyBoxes(List<ElementBox> boxes, GridFloodFill grid, List<Element> perimeter)
    {
        int matched = 0;
        foreach (var (element, bmin, bmax) in boxes)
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

    /// <summary>Диагностика НЕ сматченной стены: ось + статус первой пробы — той же самой, что
    /// тестировал <see cref="IsWallOutside"/> (обе идут из <see cref="ProbePoints"/>), иначе лог
    /// показывал бы не ту ячейку, из-за которой стена отброшена.</summary>
    private static void LogSkippedWall(WallInfo w, GridFloodFill grid, ILogger logger)
    {
        string probeInfo = " (zero-length axis)";

        foreach (var (px, py, mx, my) in ProbePoints(w, grid))
        {
            probeInfo = $" probe+({px:F2},{py:F2})={grid.CellStatus(px, py)} probe-({mx:F2},{my:F2})={grid.CellStatus(mx, my)}";
            break;
        }

        logger.LogDebug(
            "Non-perimeter wall {Id} at ({X:F2},{Y:F2})-({Ex:F2},{Ey:F2}) hw={Hw:F3}{Probe}: no probe outside",
            w.Element.Id, w.Start.X, w.Start.Y, w.End.X, w.End.Y, w.HalfWidth, probeInfo);
    }

    /// <summary>Сбор без фильтров по толщине/форме (Docs/AutoDimension.md, шаг 0):
    /// решение «фасад/не фасад» принимает только классификатор, не сбор. Дуговые/сплайновые стены и
    /// каркас тесселлируются в seal-only отрезки — запечатывают растр, но не dimensionятся (нет прямой оси).</summary>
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
                    // Room separation — игнор (контракт AGENTS.md: не входит ни в grid, ни в периметр).
                    break;

                case LocationCurve locationCurve when locationCurve.Curve is Line framingLine:
                    // ponytail: фрейминг — footprint/классификация, но не dimensionится (нет GetSideFaces).
                    walls.Add(new WallInfo(element, framingLine.GetEndPoint(0), framingLine.GetEndPoint(1), 0));
                    break;

                case LocationCurve locationCurve:
                    AddTessellatedSegments(locationCurve.Curve, 0, sealOnlySegments);
                    break;

                case LocationPoint when element is FamilyInstance fi:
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
