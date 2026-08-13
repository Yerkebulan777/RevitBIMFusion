using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryCollector
{
    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly double _elementMatchTolerance = UnitManager.MmToFoot(DimensionThresholds.ElementMatchToleranceMm);
    private const double ParallelEpsilon = 1e-9;

    public static List<Room> GetRoomsOnLevel(ViewPlan view)
    {
        Document doc = view.Document;
        var rooms = new List<Room>();

        if (view.GenLevel is not null)
        {
            FilteredElementCollector collector = new FilteredElementCollector(doc)
                .OfClass(typeof(SpatialElement)).WherePasses(new RoomFilter())
                .WherePasses(new ElementLevelFilter(view.GenLevel.Id));

            foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
            {
                if (spatialElement is Room { Location: LocationPoint, Perimeter: > 5 } room)
                {
                    rooms.Add(room);
                }
            }

            // Большие первыми: их границы — опорные до фильтра малых.
            rooms.Sort(static (left, right) => right.Area.CompareTo(left.Area));

            return rooms;
        }

        return rooms;
    }


    public static RoomCollectResult CollectBoundaryLines(
        IEnumerable<Room> rooms, ViewPlan view, IList<Element> collected, ILogger? logger = null)
    {
        var segments = new List<RoomBoundarySegment>(1000);
        var weightCache = new Dictionary<ElementId, BoundaryWeight>();
        var unrecognizedGroups = new HashSet<string>(StringComparer.Ordinal);
        var seenBoundaryIds = new HashSet<ElementId>();
        var shortDetails = new StringBuilder();
        List<AxisTarget> wallAxes = RoomLineWallExtender.CollectWallAxes(view);

        int unresolved = 0;
        int shortCulled = 0;
        int rayResolved = 0;
        var unmatched = new StringBuilder();
        var rayIds = new StringBuilder();

        foreach (Room room in rooms)
        {
            ProcessRoom(
                room,
                view,
                weightCache,
                unrecognizedGroups,
                wallAxes,
                segments,
                unmatched,
                rayIds,
                shortDetails,
                seenBoundaryIds,
                ref unresolved,
                ref shortCulled,
                ref rayResolved);
        }

        RoomLineLog.LogIds(logger, "BoundaryId по лучу", rayResolved, rayIds);

        RoomLineLog.LogIds(logger, "BoundaryId не найден", unresolved, unmatched);

        RoomLineLog.LogIds(
            logger,
            "коротких <" + (int)DimensionThresholds.PreMergeMinSegmentLengthMm + " мм",
            shortCulled,
            shortDetails);

        LogCollectedWallsWithoutBoundary(collected, seenBoundaryIds, logger);

        if (unrecognizedGroups.Count > 0)
        {
            string groups = string.Join(", ", unrecognizedGroups.OrderBy(static group => group));
            logger?.LogWarning("Неопознанные «Группа модели» ({Count}): {Groups}", unrecognizedGroups.Count, groups);
        }

        List<RoomLine> finishLines = RoomOffsetLineBuilder.Build(segments, view, logger);
        List<RoomLine> mergedLines = RoomLineMerger.MergeLines(finishLines, logger);
        List<RoomLine> offsetLines = RoomOffsetLineBuilder.ApplyOffset(mergedLines, logger);
        List<RoomLine> holeResolvedLines = RoomHolePairResolver.Apply(offsetLines, view, logger);
        List<RoomLine> afterCull = RoomBoundaryFilter.Apply(holeResolvedLines, logger);

        logger?.LogDebug(
            "room-границы: сегментов {Raw} → finish {Finish} → merge {Merged}; без id {Unresolved}; по лучу {Ray}; коротких <{MinMm} мм {ShortCulled}",
            segments.Count,
            finishLines.Count,
            mergedLines.Count,
            unresolved,
            rayResolved,
            (int)DimensionThresholds.PreMergeMinSegmentLengthMm,
            shortCulled);

        return new RoomCollectResult(finishLines, mergedLines, offsetLines, holeResolvedLines, afterCull);
    }

    // Двухфазный обход IFC-петель: (1) ElementId + тесселляция + площадь → внешний = max |area|;
    // (2) вес: дыра → RoomHole/Invisible по видимости; внешний → Resolve + кэш группы.
    // Ray-fallback (6.4): неопознанная кривая длиннее BoundaryIdRayMinLengthMm помечается в фазе 1,
    // в фазе 2 луч по наружной нормали петли до ближайшей стены; промах — подстановка prev id.
    private static void ProcessRoom(
        Room room,
        View view,
        Dictionary<ElementId, BoundaryWeight> weightCache,
        HashSet<string> unrecognizedGroups,
        IReadOnlyList<AxisTarget> wallAxes,
        List<RoomBoundarySegment> segments,
        StringBuilder unmatched,
        StringBuilder rayIds,
        StringBuilder shortDetails,
        HashSet<ElementId> seenBoundaryIds,
        ref int unresolved,
        ref int shortCulled,
        ref int rayResolved)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true);

        List<MatchCandidate> candidates = BuildMatchCandidates(room);
        var holeWeightCache = new Dictionary<ElementId, BoundaryWeight>();
        var loopBuffers = new List<(List<(ElementId ElementId, IList<XYZ> Points, XYZ Midpoint, bool RayCandidate)> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        Document doc = view.Document;

        foreach (CurveLoop curveLoop in curveLoops)
        {
            // На петлю, не на комнату: петли независимы (внешний контур + отдельная петля-дыра
            // у колонны/шахты) — подстановка id через границу петель приписала бы кусок дыры
            // последней опознанной грани внешнего контура, физически с ней не связанной.

            var polygon = new List<XYZ>();
            ElementId lastResolvedId = ElementId.InvalidElementId;
            var curves = new List<(ElementId ElementId, IList<XYZ> Points, XYZ Midpoint, bool RayCandidate)>();

            foreach (Curve curve in curveLoop)
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);

                double lengthMm = UnitManager.FootToWholeMm(curve.ApproximateLength);
                XYZ midpoint = curve.Evaluate(0.5, true);
                ElementId elementId = ResolveElementId(midpoint, candidates);

                if (lengthMm < DimensionThresholds.PreMergeMinSegmentLengthMm)
                {
                    shortCulled++;
                    RoomLineLog.AppendId(shortDetails, elementId);
                    if (elementId != ElementId.InvalidElementId)
                    {
                        _ = seenBoundaryIds.Add(elementId);
                    }

                    continue;
                }

                bool rayCandidate = elementId == ElementId.InvalidElementId
                    && lengthMm > DimensionThresholds.BoundaryIdRayMinLengthMm;

                if (elementId == ElementId.InvalidElementId)
                {
                    elementId = lastResolvedId;

                    if (!rayCandidate)
                    {
                        // Короче порога луч не пускаем: грань всё равно срежется на 9.3 по длине.
                        RoomLineLog.AppendId(unmatched, elementId);
                        unresolved++;
                    }
                }

                // У ray-кандидата в seenBoundaryIds идёт только итог фазы 2: подставленный prev id —
                // это ещё не факт границы помещения (его стену мог разрешить луч).
                if (elementId != ElementId.InvalidElementId && !rayCandidate)
                {
                    _ = seenBoundaryIds.Add(elementId);
                }

                lastResolvedId = elementId;
                curves.Add((elementId, points, midpoint, rayCandidate));
            }

            loopBuffers.Add((curves, polygon, AbsPolygonArea(polygon)));
        }

        int outerIndex = 0;
        double bestArea = -1.0;

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            if (loopBuffers[idx].AbsArea > bestArea)
            {
                bestArea = loopBuffers[idx].AbsArea;
                outerIndex = idx;
            }
        }

        var polygonLoops = new List<List<XYZ>>(loopBuffers.Count);

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            (List<(ElementId ElementId, IList<XYZ> Points, XYZ Midpoint, bool RayCandidate)> curves,
                List<XYZ> polygon, _) = loopBuffers[idx];
            bool isHole = idx != outerIndex;
            bool? ccw = null;

            foreach ((ElementId elementId, IList<XYZ> points, XYZ midpoint, bool rayCandidate) in curves)
            {
                ElementId resolvedId = elementId;

                if (rayCandidate)
                {
                    ElementId rayId = ElementId.InvalidElementId;
                    double hitMm = 0;

                    if (polygon.Count >= 3)
                    {
                        ccw ??= PlanarMath.SignedArea(
                            polygon.ConvertAll(static p => TopologyXyz.ToTopologyPoint(p))) > 0;
                        rayId = ResolveByWallRay(midpoint, points, ccw.Value, wallAxes, out hitMm);
                    }

                    if (rayId != ElementId.InvalidElementId)
                    {
                        rayResolved++;
                        RoomLineLog.AppendIdWithMm(rayIds, rayId, hitMm);
                        _ = seenBoundaryIds.Add(rayId);
                        resolvedId = rayId;
                    }
                    else
                    {
                        // Промах луча — остаёмся на подстановке prev id петли.
                        RoomLineLog.AppendId(unmatched, elementId);
                        unresolved++;

                        if (elementId != ElementId.InvalidElementId)
                        {
                            _ = seenBoundaryIds.Add(elementId);
                        }
                    }
                }

                BoundaryWeight weight = isHole
                    ? ResolveHoleWeight(resolvedId, doc, view, holeWeightCache)
                    : ResolveWeight(resolvedId, doc, view, weightCache, unrecognizedGroups);

                AddSegments(room, resolvedId, weight, points, segments);
            }

            if (polygon.Count >= 3)
            {
                polygonLoops.Add(polygon);
            }
        }

        if (polygonLoops.Count > 0)
        {
            // После обхода петель, а не до: полигон нужен только позже, при Build finish (ResolveRoomSideNormal).
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }
    }


    // Групповой вес внешнего контура — один раз на ElementId (GetElement + «Группа модели»).
    private static BoundaryWeight ResolveWeight(
        ElementId elementId,
        Document doc,
        View view,
        Dictionary<ElementId, BoundaryWeight> cache,
        HashSet<string> unrecognizedGroups)
    {
        if (!cache.TryGetValue(elementId, out BoundaryWeight weight))
        {
            weight = BoundaryWeightResolver.Resolve(doc.GetElement(elementId), view, unrecognizedGroups);
            cache[elementId] = weight;
        }

        return weight;
    }


    // Вес дыры — только видимость; отдельный кэш, не смешивается с групповым Resolve.
    private static BoundaryWeight ResolveHoleWeight(
        ElementId elementId,
        Document doc,
        View view,
        Dictionary<ElementId, BoundaryWeight> cache)
    {
        if (!cache.TryGetValue(elementId, out BoundaryWeight weight))
        {
            Element? element = doc.GetElement(elementId);
            weight = element is not null && view.IsElementVisibleInView(element)
                ? BoundaryWeight.RoomHole
                : BoundaryWeight.Invisible;
            cache[elementId] = weight;
        }

        return weight;
    }


    private static double AbsPolygonArea(List<XYZ> polygon) =>
        polygon.Count < 3
            ? 0
            : Math.Abs(PlanarMath.SignedArea(polygon.ConvertAll(static p => TopologyXyz.ToTopologyPoint(p))));


    private readonly record struct MatchCandidate(Curve Curve, ElementId Id, XYZ Center, double Radius);


    // Кривые граней комнаты — по одному GetCurve/Tessellate на грань. Раньше GetCurve() вызывался
    // внутри сопоставления, то есть для КАЖДОЙ пары «кривая контура × грань» — O(n²) вызовов API.
    private static List<MatchCandidate> BuildMatchCandidates(Room room)
    {
        var candidates = new List<MatchCandidate>();

        foreach (IList<BoundarySegment> loop in room.GetBoundarySegments(_boundaryOptions))
        {
            foreach (BoundarySegment segment in loop)
            {
                Curve curve = segment.GetCurve();
                XYZ center = curve.Evaluate(0.5, true);
                double radius = 0;

                foreach (XYZ point in curve.Tessellate())
                {
                    radius = Math.Max(radius, center.DistanceTo(point));
                }

                candidates.Add(new MatchCandidate(curve, segment.ElementId, center, radius));
            }
        }

        return candidates;
    }


    // Ближайшая грань к midpoint кривой (допуск ElementMatchToleranceMm). Project — вызов Revit API,
    // поэтому кандидат сначала отсекается арифметикой: |p − center| − radius — точная нижняя оценка
    // расстояния до кривой, ей же отсекаются заведомо худшие кандидаты и всё, что дальше допуска
    // (bestDistance стартует с него — победитель тот же, что при прежнем «минимум, потом допуск»).
    private static ElementId ResolveElementId(XYZ midpoint, List<MatchCandidate> candidates)
    {
        ElementId bestId = ElementId.InvalidElementId;
        double bestDistance = _elementMatchTolerance;

        foreach (MatchCandidate candidate in candidates)
        {
            if (midpoint.DistanceTo(candidate.Center) - candidate.Radius >= bestDistance)
            {
                continue;
            }

            IntersectionResult? projection = candidate.Curve.Project(midpoint);

            if (projection is not null)
            {
                double distance = midpoint.DistanceTo(projection.XYZPoint);

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestId = candidate.Id;
                }
            }
        }

        return bestId;
    }


    // Ray-fallback (6.4): кривая не сопоставилась ни с одной гранью комнаты → луч от середины кривой
    // по наружной нормали петли (interior слева от обхода → наружу направо от хода, и наоборот) до
    // ближайшей стены активного вида; грань ближе BoundaryIdRayMaxMm → её ElementId, иначе Invalid.
    // hitDistanceMm — дистанция до грани стены вдоль луча (для DBG `BoundaryId по лучу`).
    private static ElementId ResolveByWallRay(
        XYZ midpoint, IList<XYZ> points, bool ccwLoop, IReadOnlyList<AxisTarget> wallAxes, out double hitDistanceMm)
    {
        hitDistanceMm = 0;

        XYZ chord = points[^1] - points[0];

        // Полная окружность (колонна): направление хода не определено — луча нет.
        if (chord.GetLength() < 1e-9)
        {
            return ElementId.InvalidElementId;
        }

        // RayHitDistance и IsPerpendicular требуют нормализованных направлений: иначе порог приёмки
        // масштабировался бы длиной грани (chord в футах), а HalfWidth вычитался бы в чужих единицах.
        XYZ outward = (ccwLoop
            ? new XYZ(chord.Y, -chord.X, 0)
            : new XYZ(-chord.Y, chord.X, 0)).Normalize();

        TopologyPoint rayOrigin = TopologyXyz.ToTopologyPoint(midpoint);
        TopologyPoint rayDirection = TopologyXyz.ToTopologyPoint(outward);
        double maxFaceDistance = UnitManager.MmToFoot(DimensionThresholds.BoundaryIdRayMaxMm);
        ElementId bestId = ElementId.InvalidElementId;
        double bestDistance = double.PositiveInfinity;

        foreach (AxisTarget wall in wallAxes)
        {
            if (!VectorHelper.IsPerpendicular(outward, wall.Direction))
            {
                continue;
            }

            double? axisDistance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                TopologyXyz.ToTopologyPoint(wall.Start),
                TopologyXyz.ToTopologyPoint(wall.Direction),
                wall.Length,
                ParallelEpsilon);

            if (axisDistance is null)
            {
                continue;
            }

            double faceDistance = Math.Max(0, axisDistance.Value - wall.HalfWidth);

            if (faceDistance <= maxFaceDistance && faceDistance < bestDistance)
            {
                bestDistance = faceDistance;
                bestId = wall.Id;
            }
        }

        if (bestId != ElementId.InvalidElementId)
        {
            hitDistanceMm = UnitManager.FootToWholeMm(bestDistance);
        }

        return bestId;
    }

    // Точки петли для полигона комнаты: последняя точка кривой — первая точка следующей, дубли стыка
    // схлопываются (та же нормализация, что в GeometryHelper.TessellateBoundaryLoop).
    private static void AppendPolygonPoints(IList<XYZ> points, List<XYZ> polygon)
    {
        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            if (polygon.Count == 0 || !polygon[^1].IsAlmostEqualTo(points[idx]))
            {
                polygon.Add(points[idx]);
            }
        }
    }


    // Тесселированная кривая контура → линейные сегменты.
    private static void AddSegments(Room room, ElementId elementId, BoundaryWeight weight, IList<XYZ> points, List<RoomBoundarySegment> segments)
    {
        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            XYZ start = points[idx];
            XYZ end = points[idx + 1];

            if (start.IsAlmostEqualTo(end))
            {
                continue;
            }

            segments.Add(new RoomBoundarySegment(room, elementId, weight, Line.CreateBound(start, end)));
        }
    }


    private static void LogCollectedWallsWithoutBoundary(
        IList<Element> collected, HashSet<ElementId> seenBoundaryIds, ILogger? logger)
    {
        var missing = new StringBuilder();
        int count = 0;

        foreach (Element element in collected)
        {
            if (element is not Wall || seenBoundaryIds.Contains(element.Id))
            {
                continue;
            }

            RoomLineLog.AppendId(missing, element.Id);
            count++;
        }

        RoomLineLog.LogIds(logger, "room-miss не граница помещения", count, missing);
    }
}
