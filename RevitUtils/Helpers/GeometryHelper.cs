using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class GeometryHelper
{
    public static XYZ GetLocationPoint(Element element)
    {
        if (element.Location is LocationPoint locationPnt)
        {
            return locationPnt.Point;
        }

        if (element.Location is LocationCurve locationCurve)
        {
            return locationCurve.Curve.Evaluate(0.5, true);
        }

        // ponytail: центр границ заменяет отсутствующее положение элемента.
        BoundingBoxXYZ bbox = element.get_BoundingBox(null);
        return bbox is { Enabled: true } ? (bbox.Min + bbox.Max) * 0.5 : XYZ.Zero;
    }

    public static List<Element> GetElementsInRoom(IList<Element> elements, Room room)
    {
        Document document = room.Document;
        List<Element> elementsInRoom = [];

        foreach (Element element in elements)
        {
            XYZ location = GetLocationPoint(element);

            if (!location.IsZeroLength())
            {
                Room parkingRoom = document.GetRoomAtPoint(location);

                if (parkingRoom?.Id == room.Id)
                {
                    elementsInRoom.Add(element);
                }
            }
        }

        return elementsInRoom;
    }


    public static List<Element> SortElementsByPosition(List<Element> elements)
    {
        IEnumerable<Element> sortedQuery = from elem in elements
                                           let locationPoint = GetLocationPoint(elem)
                                           orderby Math.Round(locationPoint.Z) ascending,
                                                   Math.Round(locationPoint.Y) descending,
                                                   Math.Round(locationPoint.X) ascending
                                           select elem;

        return [.. sortedQuery];
    }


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

        if (dedupedLoops.Count == 0)
        {
            _roomPolygonCache[room.Id] = [];
            return;
        }

        int outerIndex = 0;
        double bestArea = Math.Abs(ComputePolygonSignedArea(dedupedLoops[0]));

        for (int idx = 1; idx < dedupedLoops.Count; idx++)
        {
            double area = Math.Abs(ComputePolygonSignedArea(dedupedLoops[idx]));

            if (area > bestArea)
            {
                bestArea = area;
                outerIndex = idx;
            }
        }

        for (int idx = 0; idx < dedupedLoops.Count; idx++)
        {
            List<XYZ> polygon = dedupedLoops[idx];
            bool shouldBeCcw = idx == outerIndex;
            bool isCcw = ComputePolygonSignedArea(polygon) > 0;

            if (isCcw != shouldBeCcw)
            {
                polygon.Reverse();
            }
        }

        _roomPolygonCache[room.Id] = dedupedLoops;
    }


    /// <summary>
    /// Внутренняя нормаль к сегменту finish-границы — в сторону interior полигона помещения.
    /// 1) обход CCW-полигона (устойчиво у concave вырезов колонн).
    /// 2) IsPointInsidePolygon: одна проба ±polygonProbeMm от mid.
    /// 3) fallback GetRoomAtPoint: лестница interiorStepMm × (1, 2, 3) — 50 → 100 → 150 мм.
    /// </summary>
    public static XYZ ResolveRoomSideNormal(
        Line segment,
        Room room,
        ILogger? logger = null,
        double interiorStepMm = 50.0,
        double polygonProbeMm = 150.0)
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
        logger?.LogWarning(
            "RoomSide fail Room {RoomId}",
            room.Id);

        return normal;
    }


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
        XYZ planarDelta = new XYZ(delta.X, delta.Y, 0);
        XYZ planarDirection = new XYZ(lineDirection.X, lineDirection.Y, 0);

        if (planarDirection.IsZeroLength())
        {
            return planarDelta.GetLength();
        }

        XYZ unitDirection = planarDirection.Normalize();
        double projection = planarDelta.DotProduct(unitDirection);
        XYZ closest = lineOrigin + (unitDirection * projection);

        return new XYZ(point.X - closest.X, point.Y - closest.Y, 0).GetLength();
    }


    private static double ComputePolygonSignedArea(IReadOnlyList<XYZ> polygon)
    {
        if (polygon.Count < 3)
        {
            return 0;
        }

        double area = 0;

        for (int idx = 0; idx < polygon.Count; idx++)
        {
            XYZ current = polygon[idx];
            XYZ next = polygon[(idx + 1) % polygon.Count];
            area += (current.X * next.Y) - (next.X * current.Y);
        }

        return area / 2.0;
    }


    /// <summary>Точка в interior finish-контура (полигон-с-дырами; fallback GetRoomAtPoint).</summary>
    public static bool IsPointInsideRoomInterior(Room room, XYZ point)
    {
        if (TryGetRoomPolygon(room, out List<List<XYZ>> loops) && IsPointInsidePolygon(point, loops))
        {
            return true;
        }

        return IsPointInRoom(room, point);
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
        int outerIndex = 0;
        double bestArea = 0;

        foreach (IList<BoundarySegment> loop in boundaryLoops)
        {
            List<XYZ> points = TessellateBoundaryLoop(loop);

            if (points.Count < 3)
            {
                continue;
            }

            double area = Math.Abs(ComputePolygonSignedArea(points));

            if (area > bestArea)
            {
                bestArea = area;
                outerIndex = tessellatedLoops.Count;
            }

            tessellatedLoops.Add(points);
        }

        if (tessellatedLoops.Count == 0)
        {
            return false;
        }

        // Внешний контур CCW, «дыры» — CW (см. RegisterRoomPolygon).
        for (int idx = 0; idx < tessellatedLoops.Count; idx++)
        {
            List<XYZ> polygon = tessellatedLoops[idx];
            bool shouldBeCcw = idx == outerIndex;
            bool isCcw = ComputePolygonSignedArea(polygon) > 0;

            if (isCcw != shouldBeCcw)
            {
                polygon.Reverse();
            }
        }

        loops = tessellatedLoops;
        return true;
    }


    private static List<XYZ> TessellateBoundaryLoop(IList<BoundarySegment> loop)
    {
        var points = new List<XYZ>();

        foreach (BoundarySegment segment in loop)
        {
            IList<XYZ> tessellated = segment.GetCurve().Tessellate();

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


    private static double ComputeBoundaryLoopArea(IList<BoundarySegment> loop)
    {
        List<XYZ> points = TessellateBoundaryLoop(loop);

        if (points.Count < 3)
        {
            return 0;
        }

        double area = 0;

        for (int idx = 0; idx < points.Count; idx++)
        {
            XYZ current = points[idx];
            XYZ next = points[(idx + 1) % points.Count];
            area += (current.X * next.Y) - (next.X * current.Y);
        }

        return area / 2.0;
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

    public static IList<Curve> SortCurvesContiguous(IList<Curve> curves)
    {
        const double defaultJoinToleranceMm = 5.0;
        const double maxJoinToleranceMm = 30.0;

        return SortCurvesContiguous(
            curves,
            joinTolerance: UnitManager.MmToFoot(defaultJoinToleranceMm),
            maxJoinTolerance: UnitManager.MmToFoot(maxJoinToleranceMm),
            requireClosedLoop: true);
    }

    public static IList<Curve> SortCurvesContiguous(IList<Curve> curves, double joinTolerance, double maxJoinTolerance, bool requireClosedLoop)
    {
        if (curves is null)
        {
            throw new ArgumentNullException(nameof(curves));
        }

        if (joinTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(joinTolerance), joinTolerance, "Join tolerance must be > 0.");
        }

        if (maxJoinTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxJoinTolerance), maxJoinTolerance, "Max join tolerance must be > 0.");
        }

        if (maxJoinTolerance < joinTolerance)
        {
            maxJoinTolerance = joinTolerance;
        }

        var remaining = curves.Where(c => c is not null).ToList();
        if (remaining.Count == 0)
        {
            return [];
        }

        // Строим пространственный индекс один раз — O(N) памяти, O(1) поиск кандидата в цикле.
        // Cell size = joinTolerance: endpoint'ы в пределах допуска попадают в одну ячейку или соседнюю,
        // и 3x3x3-поиск (радиус ±1 ячейка) гарантированно находит все кандидаты.
        var grid = new EndpointGrid(remaining, joinTolerance);

        int startIndex = FindDeterministicStartCurveIndex(remaining);
        Curve startCurve = remaining[startIndex];
        grid.Remove(startIndex);

        List<Curve> sorted = [startCurve];
        double tolerance = joinTolerance;
        double toleranceEps = UnitManager.MmToFoot(0.1);

        while (grid.RemainingCount > 0)
        {
            XYZ chainStart = sorted[0].GetEndPoint(0);
            XYZ chainEnd = sorted[^1].GetEndPoint(1);

            // O(1) — lookup через сетку вместо O(N) сканирования всех remaining
            Candidate? best = grid.FindBest(chainStart, chainEnd, tolerance);
            if (best is null)
            {
                // Fallback: O(N), но вызывается редко — только при увеличении tolerance
                double nearestDistance = grid.FindNearestDistance(chainStart, chainEnd);
                if (nearestDistance <= maxJoinTolerance && tolerance < maxJoinTolerance)
                {
                    tolerance = Math.Min(maxJoinTolerance, Math.Max(tolerance * 2.0, nearestDistance + toleranceEps));
                    continue;
                }

                throw CreateNotContiguousException(nearestDistance, tolerance, maxJoinTolerance);
            }

            // Индексы в EndpointGrid — оригинальные (стабильные), не сдвигаются.
            Curve nextCurve = remaining[best.Value.Index];
            grid.Remove(best.Value.Index);

            if (best.Value.Reversed)
            {
                nextCurve = nextCurve.CreateReversed();
            }

            if (best.Value.AttachToEnd)
            {
                nextCurve = SnapCurveEndpoint(nextCurve, endpointIndex: 0, chainEnd, tolerance);
                sorted.Add(nextCurve);
            }
            else
            {
                nextCurve = SnapCurveEndpoint(nextCurve, endpointIndex: 1, chainStart, tolerance);
                sorted.Insert(0, nextCurve);
            }
        }

        if (requireClosedLoop && sorted.Count > 1)
        {
            XYZ loopStart = sorted[0].GetEndPoint(0);
            XYZ loopEnd = sorted[^1].GetEndPoint(1);
            double closureGap = loopStart.DistanceTo(loopEnd);

            if (closureGap > tolerance)
            {
                if (closureGap <= maxJoinTolerance)
                {
                    double closureTolerance = Math.Min(maxJoinTolerance, Math.Max(tolerance, closureGap + toleranceEps));
                    sorted[^1] = SnapCurveEndpoint(sorted[^1], endpointIndex: 1, loopStart, closureTolerance);
                }
                else
                {
                    throw CreateNotClosedLoopException(closureGap, tolerance, maxJoinTolerance);
                }
            }
            else
            {
                sorted[^1] = SnapCurveEndpoint(sorted[^1], endpointIndex: 1, loopStart, tolerance);
            }
        }

        return sorted;
    }

    private readonly record struct Candidate(int Index, bool AttachToEnd, bool Reversed, double Distance);

    /// <summary>Пространственный индекс endpoint'ов кривых: O(1) поиск кандидата вместо O(N).
    /// Сетка с размером ячейки cellSize = joinTolerance / 10.0f гарантирует, что
    /// endpoint'ы смежных кривых попадают в одну ячейку или соседнюю.</summary>
    private sealed class EndpointGrid
    {
        private readonly Dictionary<(long X, long Y, long Z), List<(int Index, bool IsStart, XYZ Point)>> _cells = [];
        private readonly bool[] _removed;
        private readonly double _invCellSize;

        public EndpointGrid(List<Curve> curves, double cellSize)
        {
            _removed = new bool[curves.Count];
            _invCellSize = 1.0 / Math.Max(cellSize, 1e-10);

            for (int i = 0; i < curves.Count; i++)
            {
                Add(i, curves[i].GetEndPoint(0), isStart: true);
                Add(i, curves[i].GetEndPoint(1), isStart: false);
            }
        }

        private void Add(int index, XYZ point, bool isStart)
        {
            (long X, long Y, long Z) key = Snap(point);
            if (!_cells.TryGetValue(key, out List<(int Index, bool IsStart, XYZ Point)>? list))
            {
                _cells[key] = list = [];
            }
            list.Add((index, isStart, point));
        }

        private (long X, long Y, long Z) Snap(XYZ p) => (
            (long)Math.Floor(p.X * _invCellSize),
            (long)Math.Floor(p.Y * _invCellSize),
            (long)Math.Floor(p.Z * _invCellSize));

        public void Remove(int index) => _removed[index] = true;

        /// <summary>Ищет наилучший стык среди кривых, чьи endpoint'ы в 3×3×3 соседних ячейках.
        /// Проверяет 4 комбинации endpoint↔chainEnd/chainStart (аналогично исходному FindBestCandidate).
        /// Если ни один не подошёл — возвращает null (вызывающий увеличивает tolerance).</summary>
        public Candidate? FindBest(XYZ chainStart, XYZ chainEnd, double tolerance)
        {
            Candidate? best = null;
            (long X, long Y, long Z) startCell = Snap(chainStart);
            (long X, long Y, long Z) endCell = Snap(chainEnd);
            // Ключ (idx, isStart): чтобы не пропустить второй endpoint той же кривой
            // (оба endpoint'а могут оказаться в 3x3x3 окрестности для коротких кривых).
            var searched = new HashSet<(int Index, bool IsStart)>();

            // Проверяем 3×3×3 окрестность вокруг chainEnd и chainStart
            for (int pass = 0; pass < 2; pass++)
            {
                (long x, long y, long z) = pass == 0 ? endCell : startCell;
                bool attachToEnd = pass == 0;

                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        for (long dz = -1; dz <= 1; dz++)
                        {
                            (long, long, long) cell = (x + dx, y + dy, z + dz);
                            if (!_cells.TryGetValue(cell, out List<(int Index, bool IsStart, XYZ Point)>? entries))
                            {
                                continue;
                            }

                            foreach ((int idx, bool isStart, XYZ? point) in entries)
                            {
                                if (_removed[idx] || !searched.Add((idx, isStart)))
                                {
                                    continue;
                                }

                                double dist = point.DistanceTo(pass == 0 ? chainEnd : chainStart);
                                if (dist > tolerance)
                                {
                                    continue;
                                }

                                // reversed=false: кривая пристыковывается своим начальным концом
                                // reversed=true:  кривая пристыковывается своим конечным концом (разворачивается)
                                // attachToEnd: стык к chainEnd (true) или chainStart (false)
                                // Если точка — start кривой: attachToEnd → !reversed; attachToStart → reversed
                                bool reversed = attachToEnd ? !isStart : isStart;
                                ConsiderCandidate(idx, attachToEnd, reversed, dist, ref best);
                            }
                        }
                    }
                }
            }

            return best;
        }

        /// <summary>Вычисляет минимальное расстояние от концов цепи до любого active endpoint'а.
        /// Вызывается только когда FindBest вернул null (для решения об увеличении tolerance).
        /// Это O(N), но вызывается редко — только при увеличении допуска.</summary>
        public double FindNearestDistance(XYZ chainStart, XYZ chainEnd)
        {
            double min = double.PositiveInfinity;

            foreach (List<(int Index, bool IsStart, XYZ Point)> cellEntries in _cells.Values)
            {
                foreach ((int idx, bool _, XYZ? point) in cellEntries)
                {
                    if (_removed[idx])
                    {
                        continue;
                    }

                    min = Math.Min(min, point.DistanceTo(chainEnd));
                    min = Math.Min(min, point.DistanceTo(chainStart));
                }
            }

            return min;
        }

        /// <summary>Определяет количество ещё не удалённых кривых (сколько осталось вставить).</summary>
        public int RemainingCount
        {
            get
            {
                int count = 0;
                foreach (bool r in _removed)
                {
                    if (!r)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        private static void ConsiderCandidate(int index, bool attachToEnd, bool reversed, double distance, ref Candidate? best)
        {
            if (best is null || distance < best.Value.Distance)
            {
                best = new Candidate(index, attachToEnd, reversed, distance);
            }
        }
    }

    private static int FindDeterministicStartCurveIndex(List<Curve> curves)
    {
        int bestIndex = 0;
        XYZ bestPoint = MinPoint(curves[0].GetEndPoint(0), curves[0].GetEndPoint(1));

        for (int i = 1; i < curves.Count; i++)
        {
            Curve curve = curves[i];
            XYZ candidatePoint = MinPoint(curve.GetEndPoint(0), curve.GetEndPoint(1));

            if (ComparePoint(candidatePoint, bestPoint) < 0)
            {
                bestIndex = i;
                bestPoint = candidatePoint;
            }
        }

        return bestIndex;
    }

    private static Curve SnapCurveEndpoint(Curve curve, int endpointIndex, XYZ targetPoint, double tolerance)
    {
        if (endpointIndex is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(endpointIndex), endpointIndex, "Endpoint index must be 0 or 1.");
        }

        XYZ currentPoint = curve.GetEndPoint(endpointIndex);
        double distance = currentPoint.DistanceTo(targetPoint);
        if (distance <= 0 || distance > tolerance)
        {
            return curve;
        }

        switch (curve)
        {
            case Line:
                XYZ otherLinePoint = curve.GetEndPoint(1 - endpointIndex);
                XYZ lineStart = endpointIndex == 0 ? targetPoint : otherLinePoint;
                XYZ lineEnd = endpointIndex == 1 ? targetPoint : otherLinePoint;
                // ponytail: IsAlmostEqualTo совпадает с внутренним допуском Revit для нулевой линии —
                // >0 пропускало ~1e-12, на котором Line.CreateBound бросает исключение.
                return !lineStart.IsAlmostEqualTo(lineEnd) ? Line.CreateBound(lineStart, lineEnd) : curve;

            case Arc arc:
                XYZ arcStart = endpointIndex == 0 ? targetPoint : curve.GetEndPoint(0);
                XYZ arcEnd = endpointIndex == 1 ? targetPoint : curve.GetEndPoint(1);
                XYZ arcMid = arc.Evaluate(0.5, true);

                XYZ center = arc.Center;
                XYZ normal = arc.Normal;

                arcStart = ProjectToPlane(arcStart, center, normal);
                arcEnd = ProjectToPlane(arcEnd, center, normal);
                arcMid = ProjectToPlane(arcMid, center, normal);

                try
                {
                    return Arc.Create(arcStart, arcEnd, arcMid);
                }
                catch
                {
                    return curve;
                }

            default:
                return curve;
        }
    }

    private static XYZ ProjectToPlane(XYZ point, XYZ planeOrigin, XYZ planeNormal)
    {
        XYZ normal = planeNormal.Normalize();
        double signedDistance = (point - planeOrigin).DotProduct(normal);
        return point - normal.Multiply(signedDistance);
    }

    private static InvalidOperationException CreateNotContiguousException(double minGap, double tolerance, double maxTolerance)
    {
        return new InvalidOperationException(
            "Выбранные линии не образуют непрерывный контур. Проверьте стыковку линий."
            + (double.IsInfinity(minGap)
                ? string.Empty
                : $" Минимальный разрыв: ~{FormatMm(minGap)} мм (допуск {FormatMm(tolerance)} мм, максимум {FormatMm(maxTolerance)} мм)."));
    }

    private static InvalidOperationException CreateNotClosedLoopException(double closureGap, double tolerance, double maxTolerance)
    {
        return new InvalidOperationException(
            "Контур не замкнут. Проверьте стыковку линий."
            + $" Разрыв между началом и концом: ~{FormatMm(closureGap)} мм (допуск {FormatMm(tolerance)} мм, максимум {FormatMm(maxTolerance)} мм).");
    }

    private static string FormatMm(double feet)
    {
        const double feetToMillimeters = 304.8;
        double mm = feet * feetToMillimeters;
        return Math.Round(mm, 1).ToString();
    }

    private static XYZ MinPoint(XYZ first, XYZ second) => ComparePoint(first, second) <= 0 ? first : second;

    private static int ComparePoint(XYZ first, XYZ second)
    {
        int xCompare = first.X.CompareTo(second.X);
        if (xCompare != 0)
        {
            return xCompare;
        }

        int yCompare = first.Y.CompareTo(second.Y);
        return yCompare != 0 ? yCompare : first.Z.CompareTo(second.Z);
    }

    /// <summary>Вычисляет площадь плоского замкнутого контура (с тесселляцией дуг).</summary>
    public static double CalculatePolygonArea(IList<Curve> curves)
    {
        if (curves == null || curves.Count < 3)
        {
            return 0.0;
        }

        IList<Curve> sortedCurves = SortCurvesContiguous(curves);

        // Тесселлируем все кривые (включая дуги) в точки
        List<XYZ> vertices = [];

        foreach (Curve curve in sortedCurves)
        {
            IList<XYZ> tessellated = curve.Tessellate();

            // Добавляем все точки кроме последней (она совпадает с первой точкой следующей кривой)
            for (int i = 0; i < tessellated.Count - 1; i++)
            {
                vertices.Add(tessellated[i]);
            }
        }

        if (vertices.Count < 3)
        {
            return 0.0;
        }

        // Формула Shoelace для расчёта площади многоугольника
        double area = 0.0;
        int n = vertices.Count;

        for (int i = 0; i < n; i++)
        {
            XYZ current = vertices[i];
            XYZ next = vertices[(i + 1) % n];

            area += (current.X * next.Y) - (next.X * current.Y);
        }

        return Math.Abs(area) / 2.0;
    }

    /// <summary>Рекурсивно суммирует объём всех Solid в геометрии (в футах³).</summary>
    public static double GetSolidVolume(GeometryObject geometryObject)
    {
        switch (geometryObject)
        {
            case GeometryInstance geometryInstance:
                double sum = 0.0;
                foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                {
                    sum += GetSolidVolume(instanceObject);
                }
                return sum;

            case Solid solid when solid.Volume > 0:
                return solid.Volume;

            default:
                return 0.0;
        }
    }

    /// <summary>Рекурсивно находит максимальную площадь нижней горизонтальной грани.</summary>
    public static void GetMaxHorizontalDownFaceArea(GeometryObject geometryObject, ref double maxAreaSqFt)
    {
        switch (geometryObject)
        {
            case GeometryInstance geometryInstance:

                foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                {
                    GetMaxHorizontalDownFaceArea(instanceObject, ref maxAreaSqFt);
                }
                break;

            case Solid solid when solid.Faces.Size > 0:

                double horizontalArea = 0.0;

                foreach (Face face in solid.Faces)
                {
                    if (!TryGetHorizontalFaceNormal(face, out XYZ? normal))
                    {
                        continue;
                    }

                    if (normal!.IsAlmostEqualTo(XYZ.BasisZ.Negate()))
                    {
                        horizontalArea += GetHorizontalFaceArea(face);
                    }
                }

                if (horizontalArea > maxAreaSqFt)
                {
                    maxAreaSqFt = horizontalArea;
                }
                break;
        }
    }

    private static double GetHorizontalFaceArea(Face face)
    {
        try
        {
            IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
            if (loops == null || loops.Count == 0)
            {
                return face.Area;
            }

            foreach (CurveLoop loop in loops)
            {
                foreach (Curve curve in loop)
                {
                    if (curve is not Line)
                    {
                        return face.Area;
                    }
                }
            }

            double outerArea = 0.0;
            double innerAreas = 0.0;

            foreach (CurveLoop loop in loops)
            {
                double loopArea = CalculatePolygonArea(loop.ToList());
                if (loopArea <= 0.0)
                {
                    continue;
                }

                if (loopArea > outerArea)
                {
                    innerAreas += outerArea;
                    outerArea = loopArea;
                }
                else
                {
                    innerAreas += loopArea;
                }
            }

            double result = outerArea - innerAreas;
            return result > 0.0 ? result : Math.Abs(face.Area);
        }
        catch
        {
            return face.Area;
        }
    }

    private static bool TryGetHorizontalFaceNormal(Face face, out XYZ? normal)
    {
        normal = null;

        if (face is PlanarFace planarFace)
        {
            normal = planarFace.FaceNormal;
            return true;
        }

        try
        {
            BoundingBoxUV bbox = face.GetBoundingBox();
            UV center = (bbox.Min + bbox.Max) / 2.0;
            normal = face.ComputeNormal(center);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Разворачивает контур по часовой стрелке, если он ориентирован против.</summary>
    public static IList<Curve> EnsureClockwise(IList<Curve> curves, XYZ normal)
    {
        var loop = CurveLoop.Create(curves);

        // Если CounterClockwise (против часовой) -> True (для BasisZ это "вверх", стандартно)
        // Мы хотим Clockwise.
        return loop.IsCounterclockwise(normal) ? ReverseCurves(curves) : curves;
    }

    private static IList<Curve> ReverseCurves(IList<Curve> curves)
    {
        var reversed = new List<Curve>(curves.Count);

        // Идем с конца списка к началу
        for (int i = curves.Count - 1; i >= 0; i--)
        {
            reversed.Add(curves[i].CreateReversed());
        }

        return reversed;
    }

    /// <summary>Проверяет набор кривых на самопересечения. Возвращает индексы первой пересекающейся пары или null.</summary>
    public static (int Index1, int Index2)? GetSelfIntersection(IList<Curve> curves)
    {
        if (curves == null || curves.Count < 3)
        {
            return null;
        }

        // Проверяем каждую кривую со всеми остальными не-смежными кривыми
        for (int i = 0; i < curves.Count; i++)
        {
            // Смежными для i являются (i-1) и (i+1).
            // Для i=0 смежный "предыдущий" это count-1 (если замкнуто), но мы передаем список, который *должен* быть замкнут,
            // но даже если не замкнут, пересечение count-1 и 0 это стык.
            // Проще говоря, проверяем i со всеми j > i+1.
            // Исключение: если i=0, то j=count-1 это тоже смежный (замыкающий), его не проверяем как пересечение.

            for (int j = i + 2; j < curves.Count; j++)
            {
                // Если это первая и последняя кривая - они должны стыковаться, а не пересекаться "внутри".
                // Если они пересекаются в концах - это ок.
                // IntersectionResultArray не возвращает простое касание концов.

                if (i == 0 && j == curves.Count - 1)
                {
                    continue;
                }

                Curve curve1 = curves[i];
                Curve curve2 = curves[j];

                // Быстрая проверка bound box
                if (!BoundingBoxIntersects(curve1, curve2))
                {
                    continue;
                }

                SetComparisonResult result = IntersectCurves(curve1, curve2, out IntersectionResultArray intersectionResults);
                int overlapCount = intersectionResults?.Size ?? 0;

                if (result == SetComparisonResult.Overlap)
                {
                    // Если кривые накладываются (Overlap) - это точно самопересечение/дубликат
                    return (i, j);
                }

                if (overlapCount > 0)
                {
                    // Если есть точки пересечения
                    // Несмежные линии не должны касаться даже концами.
                    return (i, j);
                }
            }
        }

        return null;
    }

    private static bool BoundingBoxIntersects(Curve c1, Curve c2)
    {
        // Очень грубая проверка, но быстрая.
        // GetBoundingBox возвращает box в координатах модели (если нет трансформации).
        // У Curve метода GetBoundingBox напрямую нет (есть у Element), но можно через approx.
        // Упростим:
        XYZ p10 = c1.GetEndPoint(0);
        XYZ p11 = c1.GetEndPoint(1);
        double minX1 = Math.Min(p10.X, p11.X);
        double maxX1 = Math.Max(p10.X, p11.X);
        double minY1 = Math.Min(p10.Y, p11.Y);
        double maxY1 = Math.Max(p10.Y, p11.Y);
        // (Z игнорируем так как работаем в проекции или считаем что они в одной плоскости)

        XYZ p20 = c2.GetEndPoint(0);
        XYZ p21 = c2.GetEndPoint(1);
        double minX2 = Math.Min(p20.X, p21.X);
        double maxX2 = Math.Max(p20.X, p21.X);
        double minY2 = Math.Min(p20.Y, p21.Y);
        double maxY2 = Math.Max(p20.Y, p21.Y);

        return minX1 <= maxX2 && maxX1 >= minX2 &&
               minY1 <= maxY2 && maxY1 >= minY2;
    }

    /// <summary>Пересечение двух кривых с детальным результатом.
    /// WHY: Revit 2026 deprecates Intersect(Curve, out IntersectionResultArray);
    /// единая точка вызова держит #pragma в одном месте.</summary>
    public static SetComparisonResult IntersectCurves(Curve curve1, Curve curve2, out IntersectionResultArray results) =>
#if REVIT2026
#pragma warning disable CS0618
        curve1.Intersect(curve2, out results);
#pragma warning restore CS0618
#else
        curve1.Intersect(curve2, out results);
#endif

}
