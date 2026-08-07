using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using GeometryUtils;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class GeometryHelper
{
    private static readonly Dictionary<ElementId, List<List<XYZ>>> _roomPolygonCache = [];

    private static int _roomSideWindingCount;
    private static int _roomSidePolygonCount;
    private static int _roomSidePolygonMissCount;
    private static int _roomSideGetRoomAtPointCount;
    private static int _roomSideFailedCount;


    /// <summary>Сброс кэша полигонов и счётчиков RoomSide (вызывать в начале команды).</summary>
    public static void ClearRoomPolygonCache()
    {
        _roomPolygonCache.Clear();
        _roomSideWindingCount = 0;
        _roomSidePolygonCount = 0;
        _roomSidePolygonMissCount = 0;
        _roomSideGetRoomAtPointCount = 0;
        _roomSideFailedCount = 0;
    }


    /// <summary>Итог выбора внутренней нормали (см. ResolveRoomSideNormal).</summary>
    public static void LogRoomSideNormalSummary(ILogger? logger)
    {
        logger?.LogInformation(
            "RoomSide: winding={Winding}, polygon={Polygon}, polygonMiss={Miss}, GetRoomAtPoint={Room}, fail={Fail}",
            _roomSideWindingCount,
            _roomSidePolygonCount,
            _roomSidePolygonMissCount,
            _roomSideGetRoomAtPointCount,
            _roomSideFailedCount);
    }


    /// <summary>
    /// Регистрирует контуры finish-границы: внешний контур + внутренние «дыры» (колонны и т.п.).
    /// Внешний (наибольшая площадь) нормализуется в CCW, внутренние — в CW —
    /// interior помещения остаётся слева от обхода для каждого контура (правило polygon-with-holes).
    /// </summary>
    public static void RegisterRoomPolygon(Room room, IReadOnlyList<IReadOnlyList<XYZ>> loops)
    {
        var dedupedLoops = new List<List<XYZ>>(loops.Count);

        foreach (IReadOnlyList<XYZ> loopPoints in loops)
        {
            var polygon = new List<XYZ>(loopPoints.Count);

            foreach (XYZ point in loopPoints)
            {
                if (polygon.Count == 0 || !polygon[^1].IsAlmostEqualTo(point))
                {
                    polygon.Add(point);
                }
            }

            if (polygon.Count >= 3)
            {
                dedupedLoops.Add(polygon);
            }
        }

        NormalizeLoopsAsPolygonWithHoles(dedupedLoops);
        _roomPolygonCache[room.Id] = dedupedLoops;
    }


    /// <summary>
    /// Ориентация под polygon-with-holes: внешний контур (наибольшая площадь) — CCW,
    /// остальные («дыры» — колонны и т.п.) — CW. Interior остаётся слева от обхода любого контура.
    /// </summary>
    private static void NormalizeLoopsAsPolygonWithHoles(List<List<XYZ>> loops)
    {
        if (loops.Count == 0)
        {
            return;
        }

        double[] signedAreas = new double[loops.Count];
        int outerIndex = 0;
        double bestArea = 0;

        for (int idx = 0; idx < loops.Count; idx++)
        {
            double signedArea = loops[idx].Count < 3
                ? 0
                : PlanarMath.SignedArea(loops[idx].Select(static p => new TopologyPoint(p.X, p.Y)).ToList());
            signedAreas[idx] = signedArea;
            double area = Math.Abs(signedArea);

            if (area > bestArea)
            {
                bestArea = area;
                outerIndex = idx;
            }
        }

        for (int idx = 0; idx < loops.Count; idx++)
        {
            bool shouldBeCcw = idx == outerIndex;
            bool isCcw = signedAreas[idx] > 0;

            if (isCcw != shouldBeCcw)
            {
                loops[idx].Reverse();
            }
        }
    }


    /// <summary>
    /// Шаг 2c.1 (AutoDimension.md §2c.1): внутренняя нормаль к сегменту finish-границы — в сторону
    /// interior полигона помещения.
    /// 1) обход CCW-полигона (устойчиво у concave вырезов колонн).
    /// 2) IsPointInsidePolygon: одна проба ±polygonProbeMm от mid.
    /// 3) fallback GetRoomAtPoint: лестница interiorStepMm × (1, 2, 3) — 50 → 100 → 150 мм.
    /// </summary>
    public static XYZ ResolveRoomSideNormal(
        Line segment,
        Room room,
        ILogger? logger,
        double interiorStepMm,
        double polygonProbeMm)
    {
        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return XYZ.BasisX;
        }

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        var normal = new XYZ(-direction.Y, direction.X, 0);

        if (TryGetRoomPolygon(room, out List<List<XYZ>> loops))
        {
            if (TryResolveInwardNormalByWinding(segment, loops, polygonProbeMm, out XYZ windingNormal))
            {
                _roomSideWindingCount++;
                return windingNormal;
            }

            if (TryResolveInwardNormalByPolygonProbe(
                    segment,
                    normal,
                    loops,
                    polygonProbeMm,
                    out XYZ polygonNormal,
                    out bool plusInside,
                    out bool minusInside))
            {
                _roomSidePolygonCount++;
                logger?.LogDebug(
                    "RoomSide polygon Room {RoomId} ±{ProbeMm:F0}mm +in={PlusIn} −in={MinusIn}",
                    room.Id,
                    polygonProbeMm,
                    plusInside,
                    minusInside);

                return polygonNormal;
            }

            _roomSidePolygonMissCount++;
            logger?.LogDebug(
                "RoomSide polygon miss Room {RoomId} ±{ProbeMm:F0}mm +in={PlusIn} −in={MinusIn} → GetRoomAtPoint",
                room.Id,
                polygonProbeMm,
                plusInside,
                minusInside);
        }

        if (TryResolveInwardNormalByRoomProbes(
                segment,
                normal,
                room,
                interiorStepMm,
                out XYZ roomNormal,
                out double roomProbeStepMm))
        {
            _roomSideGetRoomAtPointCount++;
            logger?.LogDebug(
                "RoomSide GetRoomAtPoint Room {RoomId} step={StepMm:F0}mm",
                room.Id,
                roomProbeStepMm);

            return roomNormal;
        }

        _roomSideFailedCount++;

        // Все пробы отказали. Знак нормали нельзя оставлять «как получилось»: грань с вывернутым знаком
        // вылетает из merge по сонаправленности перпендикуляров, а её offset уходит наружу помещения.
        // Точка размещения помещения — детерминированный ориентир: для невыпуклых комнат она может дать
        // неверную сторону, но это по-прежнему стабильный, воспроизводимый выбор, а не случайный.
        if (room.Location is LocationPoint locationPoint)
        {
            XYZ mid = segment.Evaluate(0.5, true);

            if (normal.DotProduct(locationPoint.Point - mid) < 0)
            {
                normal = normal.Negate();
            }

            logger?.LogWarning(
                "RoomSide fail Room {RoomId}: знак нормали взят по точке размещения помещения",
                room.Id);

            return normal;
        }

        logger?.LogError(
            "RoomSide fail Room {RoomId}: знак нормали не определён — помещение без точки размещения",
            room.Id);

        return normal;
    }


    // Шаг 2c.1, уровень 1 (AutoDimension.md §2c.1): нормаль по обходу полигона (winding).
    private static bool TryResolveInwardNormalByWinding(
        Line segment,
        IReadOnlyList<List<XYZ>> loops,
        double polygonProbeMm,
        out XYZ inwardNormal)
    {
        inwardNormal = null!;

        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return false;
        }

        XYZ segDir = new XYZ(delta.X, delta.Y, 0).Normalize();
        XYZ mid = segment.Evaluate(0.5, true);

        const double parallelTolerance = 0.985;
        double maxPerpDistance = UnitManager.MmToFoot(100.0);

        int bestLoop = -1;
        int bestEdge = -1;
        double bestScore = double.MaxValue;

        for (int loopIndex = 0; loopIndex < loops.Count; loopIndex++)
        {
            List<XYZ> polygon = loops[loopIndex];

            for (int edgeIndex = 0; edgeIndex < polygon.Count; edgeIndex++)
            {
                XYZ edgeStart = polygon[edgeIndex];
                XYZ edgeEnd = polygon[(edgeIndex + 1) % polygon.Count];
                XYZ edgeDelta = edgeEnd - edgeStart;

                if (edgeDelta.IsZeroLength())
                {
                    continue;
                }

                XYZ edgeDir = new XYZ(edgeDelta.X, edgeDelta.Y, 0).Normalize();
                double parallel = Math.Abs(segDir.DotProduct(edgeDir));

                if (parallel < parallelTolerance)
                {
                    continue;
                }

                double perpDistance = DistancePointToLine2D(mid, edgeStart, edgeDir);

                if (perpDistance > maxPerpDistance)
                {
                    continue;
                }

                double score = perpDistance + ((1.0 - parallel) * 1000.0);

                if (score < bestScore)
                {
                    bestScore = score;
                    bestLoop = loopIndex;
                    bestEdge = edgeIndex;
                }
            }
        }

        if (bestEdge < 0)
        {
            return false;
        }

        List<XYZ> matchedPolygon = loops[bestLoop];
        XYZ matchedStart = matchedPolygon[bestEdge];
        XYZ matchedEnd = matchedPolygon[(bestEdge + 1) % matchedPolygon.Count];
        XYZ matchedDir = (matchedEnd - matchedStart).Normalize();

        // Внешний контур CCW, «дыры» (колонны) — CW ⇒ interior всегда слева от обхода
        // любого контура (см. RegisterRoomPolygon). Направление segment здесь не при чём:
        // после merge оно каноническое (+X/+Y), и переворот по нему давал внешнюю нормаль
        // на «обратных» рёбрах контура.
        inwardNormal = new XYZ(-matchedDir.Y, matchedDir.X, 0);

        double step = UnitManager.MmToFoot(polygonProbeMm);
        bool plusInside = IsPointInsidePolygon(mid + (inwardNormal * step), loops);
        bool minusInside = IsPointInsidePolygon(mid - (inwardNormal * step), loops);

        // Страховка: правим знак только когда проба однозначна.
        if (minusInside && !plusInside)
        {
            inwardNormal = inwardNormal.Negate();
        }

        return true;
    }


    // Шаг 2c.1, уровень 2 (AutoDimension.md §2c.1): нормаль по пробе IsPointInsidePolygon ±polygonProbeMm.
    private static bool TryResolveInwardNormalByPolygonProbe(
        Line segment,
        XYZ normal,
        IReadOnlyList<List<XYZ>> loops,
        double polygonProbeMm,
        out XYZ inwardNormal,
        out bool plusInside,
        out bool minusInside)
    {
        inwardNormal = null!;
        XYZ mid = segment.Evaluate(0.5, true);
        double step = UnitManager.MmToFoot(polygonProbeMm);
        plusInside = IsPointInsidePolygon(mid + (normal * step), loops);
        minusInside = IsPointInsidePolygon(mid - (normal * step), loops);

        if (plusInside == minusInside)
        {
            return false;
        }

        inwardNormal = plusInside ? normal : normal.Negate();
        return true;
    }


    /// <summary>
    /// GetRoomAtPoint: лестница 50 → 100 → 150 мм — толщина finish неизвестна, нужен запас.
    /// </summary>
    // Шаг 2c.1, уровень 3 (AutoDimension.md §2c.1): нормаль по лестнице GetRoomAtPoint 50/100/150 мм.
    private static bool TryResolveInwardNormalByRoomProbes(
        Line segment,
        XYZ normal,
        Room room,
        double interiorStepMm,
        out XYZ inwardNormal,
        out double probeStepMm)
    {
        inwardNormal = null!;
        probeStepMm = 0;
        double[] sampleParams = [0.25, 0.5, 0.75];
        double[] stepMm =
        [
            interiorStepMm,
            interiorStepMm * 2.0,
            interiorStepMm * 3.0,
        ];

        foreach (double param in sampleParams)
        {
            XYZ samplePoint = segment.Evaluate(param, true);

            foreach (double stepDistanceMm in stepMm)
            {
                double step = UnitManager.MmToFoot(stepDistanceMm);
                bool plusInRoom = IsInRoom(room, samplePoint + (normal * step));
                bool minusInRoom = IsInRoom(room, samplePoint - (normal * step));

                if (plusInRoom != minusInRoom)
                {
                    inwardNormal = plusInRoom ? normal : normal.Negate();
                    probeStepMm = stepDistanceMm;
                    return true;
                }
            }
        }

        return false;
    }


    private static double DistancePointToLine2D(XYZ point, XYZ lineOrigin, XYZ lineDirection)
    {
        XYZ delta = point - lineOrigin;
        var planarDelta = new XYZ(delta.X, delta.Y, 0);
        var planarDirection = new XYZ(lineDirection.X, lineDirection.Y, 0);

        if (planarDirection.IsZeroLength())
        {
            return planarDelta.GetLength();
        }

        XYZ unitDirection = planarDirection.Normalize();
        double projection = planarDelta.DotProduct(unitDirection);
        XYZ closest = lineOrigin + (unitDirection * projection);

        return new XYZ(point.X - closest.X, point.Y - closest.Y, 0).GetLength();
    }
    /// <summary>Ray casting (XY): точка внутри замкнутого полигона.</summary>
    public static bool IsPointInsidePolygon(XYZ point, IReadOnlyList<XYZ> polygon)
    {
        if (polygon.Count < 3)
        {
            return false;
        }

        double x = point.X;
        double y = point.Y;
        bool inside = false;

        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            double xi = polygon[i].X;
            double yi = polygon[i].Y;
            double xj = polygon[j].X;
            double yj = polygon[j].Y;

            if ((yi > y) != (yj > y) && x < ((xj - xi) * (y - yi) / (yj - yi)) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }


    /// <summary>
    /// Ray casting для полигона с «дырами» (внешний контур + внутренние): чётность суммы
    /// пересечений по всем контурам эквивалентна XOR результатов на каждом контуре отдельно —
    /// ориентация контуров тут роли не играет, только для <see cref="TryResolveInwardNormalByWinding"/>.
    /// </summary>
    public static bool IsPointInsidePolygon(XYZ point, IReadOnlyList<List<XYZ>> loops)
    {
        bool inside = false;

        foreach (List<XYZ> loop in loops)
        {
            if (IsPointInsidePolygon(point, loop))
            {
                inside = !inside;
            }
        }

        return inside;
    }


    private static bool TryGetRoomPolygon(Room room, out List<List<XYZ>> loops)
    {
        if (_roomPolygonCache.TryGetValue(room.Id, out List<List<XYZ>>? cached))
        {
            loops = cached;
            return cached.Count > 0;
        }

        if (!TryBuildRoomBoundaryLoops(room, out loops))
        {
            loops = [];
            _roomPolygonCache[room.Id] = loops;
            return false;
        }

        _roomPolygonCache[room.Id] = loops;
        return true;
    }


    private static bool TryBuildRoomBoundaryLoops(Room room, out List<List<XYZ>> loops)
    {
        loops = [];

        var options = new SpatialElementBoundaryOptions
        {
            SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        };

        IList<IList<BoundarySegment>>? boundaryLoops = room.GetBoundarySegments(options);

        if (boundaryLoops is null || boundaryLoops.Count == 0)
        {
            return false;
        }

        var tessellatedLoops = new List<List<XYZ>>(boundaryLoops.Count);

        foreach (IList<BoundarySegment> loop in boundaryLoops)
        {
            List<XYZ> points = TessellateBoundaryLoop(loop.Select(static segment => segment.GetCurve()));

            if (points.Count >= 3)
            {
                tessellatedLoops.Add(points);
            }
        }

        if (tessellatedLoops.Count == 0)
        {
            return false;
        }

        NormalizeLoopsAsPolygonWithHoles(tessellatedLoops);
        loops = tessellatedLoops;
        return true;
    }


    /// <summary>Тесселирует кривые в точки, схлопывая дубли на стыках сегментов.</summary>
    public static List<XYZ> TessellateBoundaryLoop(IEnumerable<Curve> curves)
    {
        var points = new List<XYZ>();

        foreach (Curve curve in curves)
        {
            IList<XYZ> tessellated = curve.Tessellate();

            for (int idx = 0; idx < tessellated.Count - 1; idx++)
            {
                XYZ point = tessellated[idx];

                if (points.Count == 0 || !points[^1].IsAlmostEqualTo(point))
                {
                    points.Add(point);
                }
            }
        }

        return points;
    }


    private static bool IsInRoom(Room room, XYZ point) => IsPointInRoom(room, point);


    /// <summary>Точка принадлежит помещению <paramref name="room"/> (через <c>GetRoomAtPoint</c>).</summary>
    public static bool IsPointInRoom(Room room, XYZ point)
    {
        if (room is null)
        {
            return false;
        }

        try
        {
            return room.Document.GetRoomAtPoint(point)?.Id == room.Id;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // GetRoomAtPoint бросает ArgumentException на NaN/Inf координатах.
            return false;
        }
    }


    public static XYZ CalculateRoomCentroid(Room room)
    {
        XYZ centroid = XYZ.Zero;

        if (room.Location is LocationPoint locationPoint)
        {
            centroid = locationPoint.Point;

            List<XYZ> boundaryPoints = [];

            if (room.Perimeter > 0)
            {
                SpatialElementBoundaryOptions options = new()
                {
                    SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish
                };

                foreach (IList<BoundarySegment> segmentLoop in room.GetBoundarySegments(options))
                {
                    foreach (BoundarySegment segment in segmentLoop)
                    {
                        Curve curve = segment.GetCurve();
                        boundaryPoints.Add(curve.GetEndPoint(0));
                        boundaryPoints.Add(curve.GetEndPoint(1));
                    }
                }

                centroid = VectorHelper.CalculateCentroid(boundaryPoints);
            }
        }

        return centroid;
    }
}
