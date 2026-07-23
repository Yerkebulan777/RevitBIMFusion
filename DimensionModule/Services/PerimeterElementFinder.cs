using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит элементы наружного периметра через grid + flood-fill «снаружи».
/// Периметрная стена: пространство за её наружной гранью соединяется с бесконечным «снаружи»
/// (достижимо flood-fill с границы сетки). Внутренняя перегородка открывается в замкнутую
/// комнату — недостижима. Не зависит от формы здания (L/балкон/двор). Заменяет точечный hull,
/// который либо зигзагал (мусор), либо сглаживал вогнутости.</summary>
public static class PerimeterElementFinder
{
    private const double GridMm = 100.0;
    private const double MarginMm = 1000.0;
    // ponytail: минимальная толщина стены для участия в периметре. Тоньше — внутренние
    // перегородки/room-separation-как-стена, они не фасад и создают ложные карманы.
    private const double MinWallThicknessMm = 100.0;
    // ponytail: порог площади кармана. Меньше этого — балкон/щель = «снаружи» (стена периметр);
    // больше — комната/двор = «внутри» (внутренняя стена). 5 м² — типичный балкон; тюнить.
    private const double MaxPocketAreaSqm = 5.0;

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<WallInfo> walls = [];
        List<(Element Element, XYZ Min, XYZ Max)> boxes = [];

        CollectGeometry(elements, walls, boxes);

        if (walls.Count == 0 && boxes.Count == 0)
        {
            logger?.LogInformation("Perimeter elements: 0 (no geometry collected)");
            return [];
        }

        // Bounding box всех футпринтов — основа сетки.
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (WallInfo w in walls)
        {
            minX = Math.Min(minX, Math.Min(w.Start.X, w.End.X) - w.HalfWidth);
            minY = Math.Min(minY, Math.Min(w.Start.Y, w.End.Y) - w.HalfWidth);
            maxX = Math.Max(maxX, Math.Max(w.Start.X, w.End.X) + w.HalfWidth);
            maxY = Math.Max(maxY, Math.Max(w.Start.Y, w.End.Y) + w.HalfWidth);
        }

        foreach ((_, XYZ bmin, XYZ bmax) in boxes)
        {
            minX = Math.Min(minX, bmin.X);
            minY = Math.Min(minY, bmin.Y);
            maxX = Math.Max(maxX, bmax.X);
            maxY = Math.Max(maxY, bmax.Y);
        }

        double cellSize = UnitManager.MmToFoot(GridMm);
        double margin = UnitManager.MmToFoot(MarginMm);
        GridFloodFill grid = GridFloodFill.Build(
            new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, margin);

        // Занятость: стены (footprint axis ± halfWidth) + bbox колонн/фрейминга.
        foreach (WallInfo w in walls)
        {
            grid.MarkRectOccupied(w.Start, w.End, w.HalfWidth);
        }

        foreach ((_, XYZ bmin, XYZ bmax) in boxes)
        {
            grid.MarkBoxOccupied(bmin, bmax);
        }

        // Flood-fill с границы сетки → пометить «снаружи» все достижимые свободные ячейки.
        grid.RunFloodFill();

        // Малые замкнутые карманы (балконы/щели двойных стен) — тоже «снаружи»: стена,
        // ограждающая балкон, остаётся периметром. Большие комнаты/дворы остаются «внутри».
        double maxPocketFt2 = UnitManager.MeterSqToFootSq(MaxPocketAreaSqm);
        int promoted = grid.PromoteSmallPockets(maxPocketFt2);

        // ponytail: probe ОБЕ стороны стены (±orientation). Раньше проверяли только +orient,
        // но wall.Orientation в Revit зависит от flip state и у ~половины периметрных стен
        // указывает ВНУТРЬ → probe падал в комнату → стена терялась (13 < convex 16).
        // Стена = периметр iff хотя бы одна сторона «снаружи». Внутренняя перегородка
        // с обеих сторон даёт комнаты → корректно не ловится. Не доверяем orientation.
        List<Element> perimeter = [];
        int wallMatched = 0;
        int matchedByPlus = 0;
        int matchedByMinus = 0;
        foreach (WallInfo w in walls)
        {
            XYZ mid = new((w.Start.X + w.End.X) * 0.5, (w.Start.Y + w.End.Y) * 0.5, 0);
            bool outsidePlus = false;
            bool outsideMinus = false;

            if (w.Orientation is { } orient && !orient.IsZeroLength())
            {
                double off = w.HalfWidth + cellSize;
                outsidePlus = grid.IsOutside(new XYZ(mid.X + (orient.X * off), mid.Y + (orient.Y * off), 0));
                outsideMinus = grid.IsOutside(new XYZ(mid.X - (orient.X * off), mid.Y - (orient.Y * off), 0));
            }
            else
            {
                // Фрейминг (нет Orientation): периметр если ячейка рядом с осью «снаружи».
                // ponytail: фрейминг не dimensionится (нет GetSideFaces), классификация грубая.
                double off = cellSize;
                outsidePlus = grid.IsOutside(new XYZ(mid.X + off, mid.Y, 0)) ||
                              grid.IsOutside(new XYZ(mid.X, mid.Y + off, 0));
                outsideMinus = grid.IsOutside(new XYZ(mid.X - off, mid.Y, 0)) ||
                               grid.IsOutside(new XYZ(mid.X, mid.Y - off, 0));
            }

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
                // Диагностика НЕ сматченных стен: координаты оси + orient + точные probe-точки.
                // ponytail: Debug-уровень, только при включённой трассировке.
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
        }

        int boxMatched = 0;
        foreach ((Element element, XYZ bmin, XYZ bmax) in boxes)
        {
            // Колонна = периметр если ячейка сразу за bbox «снаружи» (хотя бы с одной стороны).
            // ponytail: колонны не dimensionятся, только выбор; грубая классификация.
            double cx = (bmin.X + bmax.X) * 0.5;
            double cy = (bmin.Y + bmax.Y) * 0.5;
            double off = (((bmax.X - bmin.X) * 0.5) + ((bmax.Y - bmin.Y) * 0.5)) * 0.5 + cellSize;
            if (grid.IsOutside(new XYZ(cx + off, cy, 0)) ||
                grid.IsOutside(new XYZ(cx - off, cy, 0)) ||
                grid.IsOutside(new XYZ(cx, cy + off, 0)) ||
                grid.IsOutside(new XYZ(cx, cy - off, 0)))
            {
                perimeter.Add(element);
                boxMatched++;
            }
        }

        logger?.LogInformation(
            "Perimeter elements: {Perimeter} ({WallMatched}/{Walls} walls [+{Plus}/-{Minus} sides], {BoxMatched}/{Boxes} boxes), grid {Cols}x{Rows}, pockets promoted {Promoted} cells (<{PocketSqm:F1}m²)",
            perimeter.Count, wallMatched, walls.Count, matchedByPlus, matchedByMinus, boxMatched, boxes.Count, grid.Cols, grid.Rows, promoted, MaxPocketAreaSqm);

        return perimeter;
    }

    private static void CollectGeometry(
        FilteredElementCollector elements,
        List<WallInfo> walls,
        List<(Element Element, XYZ Min, XYZ Max)> boxes)
    {
        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve when locationCurve.Curve is Line line:
                    // ponytail: только прямые стены (Wall) дают dimension-ссылки; дуговые стены
                    // и фрейминг — footprint/классификация, но не dimensionятся (только Line в кластеризаторе).
                    if (element is Wall wall)
                    {
                        // Тонкие стены (внутренние перегородки/room-separation-как-стена) не фасад —
                        // пропускаем. Они создавали ложные карманы и мешали flood-fill.
                        if (wall.Width >= UnitManager.MmToFoot(MinWallThicknessMm))
                        {
                            walls.Add(new WallInfo(element, line.GetEndPoint(0), line.GetEndPoint(1), wall.Width * 0.5, wall.Orientation));
                        }
                    }
                    else
                    {
                        walls.Add(new WallInfo(element, line.GetEndPoint(0), line.GetEndPoint(1), 0, null));
                    }

                    break;

                case LocationPoint when element is FamilyInstance fi:
                    BoundingBoxXYZ? bbox = fi.get_BoundingBox(null);
                    if (bbox is not null)
                    {
                        boxes.Add((element, new XYZ(bbox.Min.X, bbox.Min.Y, 0), new XYZ(bbox.Max.X, bbox.Max.Y, 0)));
                    }

                    break;

                // Room separation — игнор (контракт AGENTS.md: не входит в периметр).
            }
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
