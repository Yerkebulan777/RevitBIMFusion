using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит элементы наружного периметра через grid + flood-fill «снаружи».
/// Периметрная стена: пространство за её наружной гранью соединяется с бесконечным «снаружи»
/// (достижимо flood-fill с границы сетки). Внутренняя перегородка открывается в замкнутую
/// комнату — недостижима. Не зависит от формы здания (L/балкон/двор). Заменяет точечный hull,
/// который либо зигзагал (мусор), либо сглаживал вогнутости.</summary>
public static class PerimeterElementFinder
{
    private const double GridMm = 300.0;
    private const double MarginMm = 1000.0;

    // Границаплощади кармана. Меньше этого — балкон/щель = «снаружи» (стена периметр);
    // больше — комната/двор = «внутри» (внутренняя стена). 5 м² — типичный балкон; тюнить.
    private const double MaxPocketAreaSqm = 5.0;


    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<WallInfo> walls = [];
        List<(Element Element, XYZ Min, XYZ Max)> boxes = [];
        List<(XYZ Start, XYZ End, double HalfWidth)> sealOnlySegments = [];

        CollectGeometry(elements, walls, boxes, sealOnlySegments);

        if (walls.Count == 0 && boxes.Count == 0)
        {
            logger?.LogInformation("Perimeter elements: 0 (no geometry collected)");
            return [];
        }

        double cellSize = UnitManager.MmToFoot(GridMm);

        (GridFloodFill grid, int promoted) = BuildGrid(walls, boxes, sealOnlySegments, cellSize);

        int wallMatched = 0;
        int matchedByPlus = 0;
        int matchedByMinus = 0;

        List<Element> perimeter = [];

        foreach (WallInfo w in walls)
        {
            (bool outsidePlus, bool outsideMinus) = IsWallOutside(w, grid, cellSize);

            if (outsidePlus || outsideMinus)
            {
                perimeter.Add(w.Element);
                wallMatched++;
                if (outsidePlus && !outsideMinus)
                {
                    matchedByPlus++;
                }
                else if (outsideMinus && !outsidePlus)
                {
                    matchedByMinus++;
                }
            }
            else if (logger is not null && logger.IsEnabled(LogLevel.Debug))
            {
                LogSkippedWall(w, grid, cellSize, logger);
            }
        }

        int boxMatched = ClassifyBoxes(boxes, grid, cellSize, perimeter);

        logger?.LogInformation(
            "Perimeter elements: {Perimeter} ({WallMatched}/{Walls} walls [+{Plus}/-{Minus} sides], {BoxMatched}/{Boxes} boxes, {SealOnly} seal-only segments), grid {Cols}x{Rows}, pockets promoted {Promoted} cells (<{PocketSqm:F1}m²)",
            perimeter.Count, wallMatched, walls.Count, matchedByPlus, matchedByMinus, boxMatched, boxes.Count, sealOnlySegments.Count, grid.Cols, grid.Rows, promoted, MaxPocketAreaSqm);

        return perimeter;
    }

    /// <summary>Строит grid: bbox футпринтов → занятость стен/боксов/seal-only сегментов → flood-fill →
    /// promote малых карманов. seal-only сегменты (дуговые/сплайновые стены и каркас — тесселлированные
    /// в отрезки) только запечатывают растр; в классификации (<see cref="IsWallOutside"/>) не участвуют.</summary>
    private static (GridFloodFill Grid, int Promoted) BuildGrid(
        List<WallInfo> walls, List<(Element Element, XYZ Min, XYZ Max)> boxes,
        List<(XYZ Start, XYZ End, double HalfWidth)> sealOnlySegments, double cellSize)
    {
        IEnumerable<(XYZ Start, XYZ End, double HalfWidth)> segments =
            walls.Select(w => (w.Start, w.End, w.HalfWidth)).Concat(sealOnlySegments);

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach ((XYZ s, XYZ e, double hw) in segments)
        {
            minX = Math.Min(minX, Math.Min(s.X, e.X) - hw);
            minY = Math.Min(minY, Math.Min(s.Y, e.Y) - hw);
            maxX = Math.Max(maxX, Math.Max(s.X, e.X) + hw);
            maxY = Math.Max(maxY, Math.Max(s.Y, e.Y) + hw);
        }

        foreach ((_, XYZ bmin, XYZ bmax) in boxes)
        {
            minX = Math.Min(minX, bmin.X);
            minY = Math.Min(minY, bmin.Y);
            maxX = Math.Max(maxX, bmax.X);
            maxY = Math.Max(maxY, bmax.Y);
        }

        double margin = UnitManager.MmToFoot(MarginMm);
        var grid = GridFloodFill.Build(
            new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        foreach ((XYZ s, XYZ e, double hw) in segments)
        {
            grid.MarkRectOccupied(s, e, hw);
        }

        foreach ((_, XYZ bmin, XYZ bmax) in boxes)
        {
            grid.MarkBoxOccupied(bmin, bmax);
        }

        grid.RunFloodFill();
        int promoted = grid.PromoteSmallPockets(UnitManager.MeterSqToFootSq(MaxPocketAreaSqm));
        return (grid, promoted);
    }

    /// <summary>Единственный владелец probe-геометрии. probe ОБЕ стороны (±orientation):
    /// wall.Orientation в Revit flip-state ненадёжен, у ~половины периметрных стен указывает внутрь.
    /// Стена = периметр iff хотя бы одна сторона «снаружи». Внутренняя перегородка с обеих
    /// сторон даёт комнаты → корректно не ловится.</summary>
    private static (bool OutsidePlus, bool OutsideMinus) IsWallOutside(WallInfo w, GridFloodFill grid, double cellSize)
    {
        XYZ mid = new((w.Start.X + w.End.X) * 0.5, (w.Start.Y + w.End.Y) * 0.5, 0);

        if (w.Orientation is { } orient && !orient.IsZeroLength())
        {
            double off = w.HalfWidth + cellSize;
            bool outsidePlus = grid.IsOutside(new XYZ(mid.X + (orient.X * off), mid.Y + (orient.Y * off), 0));
            bool outsideMinus = grid.IsOutside(new XYZ(mid.X - (orient.X * off), mid.Y - (orient.Y * off), 0));
            return (outsidePlus, outsideMinus);
        }

        // Фрейминг (нет Orientation): периметр если ячейка рядом с осью «снаружи».
        // ponytail: фрейминг не dimensionится (нет GetSideFaces), классификация грубая.
        double f = cellSize;
        bool plus = grid.IsOutside(new XYZ(mid.X + f, mid.Y, 0)) ||
                    grid.IsOutside(new XYZ(mid.X, mid.Y + f, 0));
        bool minus = grid.IsOutside(new XYZ(mid.X - f, mid.Y, 0)) ||
                     grid.IsOutside(new XYZ(mid.X, mid.Y - f, 0));
        return (plus, minus);
    }

    /// <summary>Колонна/фрейминг = периметр если ячейка сразу за bbox «снаружи» (хотя бы с одной стороны).</summary>
    private static int ClassifyBoxes(List<(Element Element, XYZ Min, XYZ Max)> boxes, GridFloodFill grid, double cellSize, List<Element> perimeter)
    {
        int matched = 0;
        foreach ((Element element, XYZ bmin, XYZ bmax) in boxes)
        {
            double cx = (bmin.X + bmax.X) * 0.5;
            double cy = (bmin.Y + bmax.Y) * 0.5;
            double off = ((((bmax.X - bmin.X) * 0.5) + ((bmax.Y - bmin.Y) * 0.5)) * 0.5) + cellSize;
            if (grid.IsOutside(new XYZ(cx + off, cy, 0)) ||
                grid.IsOutside(new XYZ(cx - off, cy, 0)) ||
                grid.IsOutside(new XYZ(cx, cy + off, 0)) ||
                grid.IsOutside(new XYZ(cx, cy - off, 0)))
            {
                perimeter.Add(element);
                matched++;
            }
        }

        return matched;
    }

    /// <summary>Диагностика НЕ сматченной стены: координаты оси + orient + точные probe-точки и их статус.</summary>
    private static void LogSkippedWall(WallInfo w, GridFloodFill grid, double cellSize, ILogger logger)
    {
        XYZ mid = new((w.Start.X + w.End.X) * 0.5, (w.Start.Y + w.End.Y) * 0.5, 0);
        string probeInfo;
        if (w.Orientation is { } o && !o.IsZeroLength())
        {
            double off = w.HalfWidth + cellSize;
            XYZ pp = new(mid.X + (o.X * off), mid.Y + (o.Y * off), 0);
            XYZ pm = new(mid.X - (o.X * off), mid.Y - (o.Y * off), 0);
            probeInfo = $" probe+({pp.X:F2},{pp.Y:F2})={grid.CellStatus(pp)} probe-({pm.X:F2},{pm.Y:F2})={grid.CellStatus(pm)}";
        }
        else
        {
            probeInfo = " (no orientation, framing)";
        }

        logger.LogDebug(
            "Non-perimeter wall {Id} at ({X:F2},{Y:F2})-({Ex:F2},{Ey:F2}) hw={Hw:F3} orient={Ox:F2},{Oy:F2}{Probe}: neither side outside",
            w.Element.Id, w.Start.X, w.Start.Y, w.End.X, w.End.Y, w.HalfWidth,
            w.Orientation?.X ?? 0, w.Orientation?.Y ?? 0, probeInfo);
    }

    private static readonly ElementId _roomSeparationCategoryId = BuiltInCategory.OST_RoomSeparationLines.ToElementId();

    /// <summary>Сбор без фильтров по толщине/форме (Docs/ExteriorWallDetection.md §3, инвариант 1):
    /// решение «фасад/не фасад» принимает только классификатор, не сбор. Дуговые/сплайновые стены и
    /// каркас тесселлируются в seal-only отрезки — запечатывают растр, но не dimensionятся (нет прямой оси).</summary>
    private static void CollectGeometry(
        FilteredElementCollector elements,
        List<WallInfo> walls,
        List<(Element Element, XYZ Min, XYZ Max)> boxes,
        List<(XYZ Start, XYZ End, double HalfWidth)> sealOnlySegments)
    {
        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve when element is Wall wall:
                    double halfWidth = wall.Width * 0.5;
                    if (locationCurve.Curve is Line line)
                    {
                        walls.Add(new WallInfo(element, line.GetEndPoint(0), line.GetEndPoint(1), halfWidth, wall.Orientation));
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
                    walls.Add(new WallInfo(element, framingLine.GetEndPoint(0), framingLine.GetEndPoint(1), 0, null));
                    break;

                case LocationCurve locationCurve:
                    AddTessellatedSegments(locationCurve.Curve, 0, sealOnlySegments);
                    break;

                case LocationPoint when element is FamilyInstance fi:
                    BoundingBoxXYZ? bbox = fi.get_BoundingBox(null);
                    if (bbox is not null)
                    {
                        boxes.Add((element, new XYZ(bbox.Min.X, bbox.Min.Y, 0), new XYZ(bbox.Max.X, bbox.Max.Y, 0)));
                    }

                    break;
            }
        }
    }

    private static void AddTessellatedSegments(Curve curve, double halfWidth, List<(XYZ Start, XYZ End, double HalfWidth)> sealOnlySegments)
    {
        IList<XYZ> points = curve.Tessellate();
        for (int i = 0; i < points.Count - 1; i++)
        {
            sealOnlySegments.Add((points[i], points[i + 1], halfWidth));
        }
    }


    /// <summary>Центроид осей/точек элементов — для направления линии размера в <see cref="DimensionService"/>.</summary>
    public static XYZ ComputeBuildingCentroid(FilteredElementCollector elements)
    {
        var mids = new List<XYZ>();

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                // ponytail: room separation (LocationCurve, не Wall/FamilyInstance) исключён —
                // иначе внутренние линии уводят центроид от центра здания.
                case LocationCurve locationCurve when element is Wall or FamilyInstance:
                    mids.Add(locationCurve.Curve.Evaluate(0.5, true));
                    break;

                case LocationPoint locationPoint:
                    mids.Add(locationPoint.Point);
                    break;
            }
        }

        return mids.Count == 0 ? XYZ.Zero : VectorHelper.CalculateCentroid(mids);
    }

    private sealed record WallInfo(Element Element, XYZ Start, XYZ End, double HalfWidth, XYZ? Orientation);
}
