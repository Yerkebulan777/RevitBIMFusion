using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Группирует стены периметра в коллинеарные сегменты для dimension:
/// сортировка вдоль оси, обрыв при |Δperp| наружной грани &gt; <see cref="PlanDimensionThresholds.PerimeterFacadeToleranceMm"/>.
/// </summary>
public static class WallCollinearClusterer
{
    private sealed record WallSegmentEntry(Wall Wall, double AlongMin, double AlongMax, double FaceOutwardCoord);


    public static (List<(XYZ Direction, List<Element> Elements)> Segments, PerimeterClusterSkipStats Stats) Cluster(
        IList<Element> elements,
        XYZ buildingCentroid,
        GridFloodFill? outsideGrid,
        ILogger? logger = null)
    {
        var stats = new PerimeterClusterSkipStats();
        List<(XYZ Direction, List<(Wall Wall, double AlongMin, double AlongMax)> Group)> directionGroups = [];

        foreach (Element element in elements)
        {
            if (element is not Wall wall)
            {
                stats.NotWall++;
                continue;
            }

            if (wall.Location is not LocationCurve { Curve: Line line })
            {
                stats.NotLinearWall++;
                continue;
            }

            XYZ direction = VectorHelper.CanonicalGridDirection(line.Direction);
            XYZ start = line.GetEndPoint(0);
            XYZ end = line.GetEndPoint(1);
            double alongMin = Math.Min(start.DotProduct(direction), end.DotProduct(direction));
            double alongMax = Math.Max(start.DotProduct(direction), end.DotProduct(direction));

            int index = directionGroups.FindIndex(group => VectorHelper.IsParallel(group.Direction, direction));

            if (index >= 0)
            {
                directionGroups[index].Group.Add((wall, alongMin, alongMax));
            }
            else
            {
                directionGroups.Add((direction, [(wall, alongMin, alongMax)]));
            }
        }

        double facadeTolerance = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterFacadeToleranceMm);
        double alongGapThreshold = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterCollinearGapMm);
        List<(XYZ Direction, List<Element> Elements)> result = [];
        int linearWallCount = directionGroups.Sum(group => group.Group.Count);

        foreach ((XYZ direction, List<(Wall Wall, double AlongMin, double AlongMax)> group) in directionGroups)
        {
            XYZ perpAxis = XYZ.BasisZ.CrossProduct(direction);

            if (perpAxis.IsZeroLength())
            {
                stats.NoOutwardFace += group.Count;
                continue;
            }

            perpAxis = perpAxis.Normalize();
            double centroidCoord = buildingCentroid.DotProduct(perpAxis);

            // Одно каноническое направление объединяет ДВЕ противоположные стороны здания
            // (напр. восточный и западный фасад для dir=[0,1]) — стены делятся по стороне, чтобы
            // сортировка вдоль оси не перемешивала стены с разных сторон (иначе почти каждая пара
            // соседних по along стен даёт facadeBreak и сегмент рвётся на одиночные стены).
            //
            // Сторона — по flood-fill сетке (та же, что «снаружи» для отбора периметра), не по
            // центроиду: на Г/П-образном плане, в нишах и у выступающих крыльев знак координаты
            // грани относительно центроида не совпадает с физической стороной здания и рвёт
            // сегмент на середине прямого фасада. Центроид — fallback, если сетка недоступна или
            // голосов 0 (обе стороны стены «внутри» — замкнутый двор/атриум).
            List<WallSegmentEntry> positiveSide = [];
            List<WallSegmentEntry> negativeSide = [];

            foreach ((Wall wall, double alongMin, double alongMax) in group)
            {
                // Сторона определяется ПЕРВОЙ: наружная грань выбирается уже по ней, а не по
                // центроиду. Иначе на невыпуклом плане у стены возле реентрант-угла берётся
                // внутренняя грань, её FaceOutwardCoord выпадает из ряда своей же стороны и
                // facadeBreak рвёт прямой фасад на одиночные сегменты.
                bool isPositiveSide = ResolveWallSide(wall, perpAxis, centroidCoord, outsideGrid);
                XYZ outwardAxis = isPositiveSide ? perpAxis : perpAxis.Negate();

                if (!WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis(
                        wall,
                        outwardAxis,
                        out _,
                        out XYZ faceCenter))
                {
                    stats.NoOutwardFace++;
                    logger?.LogDebug(
                        "Шаг 1b: wall {WallId} — наружная грань не найдена",
                        wall.Id);
                    continue;
                }

                // Проекция на outwardAxis (не canonical perpAxis): «дальше наружу» тогда всегда
                // означает бОльшее значение на обеих сторонах, и Math.Max в BuildSegmentsForSide
                // ниже корректно берёт самую наружную грань независимо от знака стороны — с
                // perpAxis на negativeSide Max находил ближайшую к центроиду грань, а не дальнюю.
                var entry = new WallSegmentEntry(wall, alongMin, alongMax, faceCenter.DotProduct(outwardAxis));

                (isPositiveSide ? positiveSide : negativeSide).Add(entry);
            }

            BuildSegmentsForSide(positiveSide, direction, facadeTolerance, alongGapThreshold, result, stats, logger);
            BuildSegmentsForSide(negativeSide, direction, facadeTolerance, alongGapThreshold, result, stats, logger);
        }

        logger?.LogInformation(
            "Шаг 1b: кластеризация {LinearCount} стен → {SegmentCount} сегментов, пропуски: notWall={NotWall}, notLinear={NotLinear}, noFace={NoFace}, singleWall={SingleWall}",
            linearWallCount,
            result.Count,
            stats.NotWall,
            stats.NotLinearWall,
            stats.NoOutwardFace,
            stats.SingleWallSegment);

        return (result, stats);
    }


    // Сторона здания для одной стены: голосование по сетке, fallback — центроид.
    // Fallback сравнивает середину ОСИ стены, а не центр наружной грани: выбор грани сам зависит
    // от стороны, и брать его здесь — циклическая зависимость.
    private static bool ResolveWallSide(Wall wall, XYZ perpAxis, double centroidCoord, GridFloodFill? outsideGrid)
    {
        int votes = outsideGrid?.VoteOutsideSide(wall, perpAxis) ?? 0;

        if (votes != 0)
        {
            return votes > 0;
        }

        return wall.Location is LocationCurve locationCurve
            && locationCurve.Curve.Evaluate(0.5, true).DotProduct(perpAxis) >= centroidCoord;
    }


    /// <summary>Сортировка вдоль оси + обрыв по |Δperp| / gap — для стен уже одной физической стороны здания.</summary>
    private static void BuildSegmentsForSide(
        List<WallSegmentEntry> entries,
        XYZ direction,
        double facadeTolerance,
        double alongGapThreshold,
        List<(XYZ Direction, List<Element> Elements)> result,
        PerimeterClusterSkipStats stats,
        ILogger? logger)
    {
        if (entries.Count == 0)
        {
            return;
        }

        entries.Sort((left, right) => left.AlongMin.CompareTo(right.AlongMin));

        List<Wall> current = [];
        double refOutward = entries[0].FaceOutwardCoord;
        double currentAlongMax = entries[0].AlongMax;
        var subgroupSizes = new List<int>();

        void FlushSegment()
        {
            if (current.Count >= 2)
            {
                subgroupSizes.Add(current.Count);
                result.Add((direction, [.. current.Cast<Element>()]));
            }
            else if (current.Count == 1)
            {
                stats.SingleWallSegment++;
                logger?.LogDebug(
                    "Шаг 1b: одиночный сегмент wall {WallId}, dir=[{X:F2},{Y:F2}]",
                    current[0].Id,
                    direction.X,
                    direction.Y);
            }

            current = [];
        }

        foreach (WallSegmentEntry entry in entries)
        {
            bool facadeBreak = Math.Abs(entry.FaceOutwardCoord - refOutward) > facadeTolerance;
            bool alongBreak = current.Count > 0 && entry.AlongMin - currentAlongMax > alongGapThreshold;

            if (current.Count > 0 && (facadeBreak || alongBreak))
            {
                FlushSegment();
                refOutward = entry.FaceOutwardCoord;
            }

            if (current.Count == 0)
            {
                refOutward = entry.FaceOutwardCoord;
            }
            else
            {
                refOutward = Math.Max(refOutward, entry.FaceOutwardCoord);
            }

            current.Add(entry.Wall);
            currentAlongMax = Math.Max(currentAlongMax, entry.AlongMax);
        }

        FlushSegment();

        logger?.LogDebug(
            "Периметр направление [{X:F2},{Y:F2}]: {Groups} сегментов, размеры {Sizes}",
            direction.X,
            direction.Y,
            subgroupSizes.Count,
            string.Join("/", subgroupSizes));
    }
}
