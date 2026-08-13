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

        int noId = 0;
        int shortCulled = 0;
        int rayResolved = 0;
        int rayInverted = 0;
        var rayIds = new StringBuilder();
        var ifcClosure = new IfcClosureLog();
        int gapInserted = 0;
        int gapCorners = 0;
        int gapCollinear = 0;

        foreach (Room room in rooms)
        {
            ProcessRoom(
                room,
                view,
                logger,
                weightCache,
                unrecognizedGroups,
                wallAxes,
                segments,
                rayIds,
                shortDetails,
                seenBoundaryIds,
                ifcClosure,
                ref noId,
                ref shortCulled,
                ref rayResolved,
                ref rayInverted,
                ref gapInserted,
                ref gapCorners,
                ref gapCollinear);
        }

        ifcClosure.Write(logger);
        logger?.LogDebug(
            "room-ifc разрывы: вставлено {Inserted}, угол {Corners}, коллинеарных {Collinear}",
            gapInserted,
            gapCorners,
            gapCollinear);
        RoomLineLog.LogIds(logger, "BoundaryId по лучу", rayResolved, rayIds);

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
            "room-границы: сегментов {Raw} → finish {Finish} → merge {Merged}; без id {NoId}; по лучу {Ray} (инверсия {Inverted}); коротких <{MinMm} мм {ShortCulled}",
            segments.Count,
            finishLines.Count,
            mergedLines.Count,
            noId,
            rayResolved,
            rayInverted,
            (int)DimensionThresholds.PreMergeMinSegmentLengthMm,
            shortCulled);

        return new RoomCollectResult(finishLines, mergedLines, offsetLines, holeResolvedLines, afterCull);
    }

    // Двухфазный обход IFC-петель: (0) закрытие разрывов (вставка / угол / середина) до ElementId;
    // (1) тесселляция + полигон + прямое сопоставление ElementId по
    // середине кривой; площадь → внешний = max |area|; полигон регистрируется (RegisterRoomPolygon),
    // после чего доступна сторона помещения. (2) неопознанные кривые длиннее BoundaryIdRayMinLengthMm —
    // луч наружу (из той же winding-нормали, что у finish-линий) до ближайшей стены; промах остаётся
    // без ElementId → вес Invisible → отсев на 9.3. Подстановки prev id нет.
    private static void ProcessRoom(
        Room room,
        View view,
        ILogger? logger,
        Dictionary<ElementId, BoundaryWeight> weightCache,
        HashSet<string> unrecognizedGroups,
        IReadOnlyList<AxisTarget> wallAxes,
        List<RoomBoundarySegment> segments,
        StringBuilder rayIds,
        StringBuilder shortDetails,
        HashSet<ElementId> seenBoundaryIds,
        IfcClosureLog ifcClosure,
        ref int noId,
        ref int shortCulled,
        ref int rayResolved,
        ref int rayInverted,
        ref int gapInserted,
        ref int gapCorners,
        ref int gapCollinear)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true)
            ?? Array.Empty<CurveLoop>();
        ifcClosure.Record(room, curveLoops);

        List<MatchCandidate> candidates = BuildMatchCandidates(room);
        var holeWeightCache = new Dictionary<ElementId, BoundaryWeight>();
        var loopBuffers = new List<(List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        Document doc = view.Document;

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();
            var curves = new List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)>();

            foreach (Curve curve in RoomIfcLoopCloser.Close(curveLoop, ref gapInserted, ref gapCorners, ref gapCollinear))
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);

                double lengthMm = UnitManager.FootToWholeMm(curve.ApproximateLength);
                XYZ midpoint = curve.Evaluate(0.5, true);
                ElementId directId = ResolveElementId(midpoint, candidates);

                if (lengthMm < DimensionThresholds.PreMergeMinSegmentLengthMm)
                {
                    shortCulled++;
                    RoomLineLog.AppendId(shortDetails, directId);

                    // И короткие сегменты — границы помещения: без пометки стена, у которой только
                    // <50 мм грань, ложно всплыла бы в room-miss.
                    if (directId != ElementId.InvalidElementId)
                    {
                        _ = seenBoundaryIds.Add(directId);
                    }

                    continue;
                }

                curves.Add((directId, points, midpoint, lengthMm));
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

        // Полигон регистрируется до разрешения ElementId лучом: направление «наружу» берётся из того же
        // winding-механизма (внешний CCW, дыры CW ⇒ interior слева), что и внутренняя нормаль finish-линий.
        var polygonLoops = new List<List<XYZ>>(loopBuffers.Count);

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            List<XYZ> polygon = loopBuffers[idx].Polygon;

            if (polygon.Count >= 3)
            {
                polygonLoops.Add(polygon);
            }
        }

        if (polygonLoops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            (List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> curves,
                _, _) = loopBuffers[idx];
            bool isHole = idx != outerIndex;

            foreach ((ElementId directId, IList<XYZ> points, XYZ midpoint, double lengthMm) in curves)
            {
                ElementId resolvedId = directId;

                if (resolvedId == ElementId.InvalidElementId
                    && lengthMm > DimensionThresholds.BoundaryIdRayMinLengthMm)
                {
                    ElementId rayId = ResolveByWallRay(midpoint, points, room, wallAxes, out double hitMm, out bool viaMirror, logger);

                    if (rayId != ElementId.InvalidElementId)
                    {
                        rayResolved++;

                        if (viaMirror)
                        {
                            rayInverted++;
                        }

                        RoomLineLog.AppendIdWithMm(rayIds, rayId, hitMm);
                        resolvedId = rayId;
                    }
                }

                if (resolvedId == ElementId.InvalidElementId)
                {
                    noId++;
                }
                else
                {
                    _ = seenBoundaryIds.Add(resolvedId);
                }

                BoundaryWeight weight = isHole
                    ? ResolveHoleWeight(resolvedId, doc, view, holeWeightCache)
                    : ResolveWeight(resolvedId, doc, view, weightCache, unrecognizedGroups);

                AddSegments(room, resolvedId, weight, points, segments);
            }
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


    // Ray-fallback (2.5): кривая не сопоставилась с гранями комнаты → луч от середины кривой по
    // наружной нормали (из winding-механизма GeometryHelper: та же сторона, что у finish-линий, но
    // наружу) до ближайшей стены активного вида; грань ближе BoundaryIdRayMaxMm → её ElementId.
    // Двойной fallback: если прямой луч промахнулся, а зеркальный (в противоположную сторону) попал
    // в допуск — это инверсия знака winding-нормали, а не отсутствие стены; принимаем зеркальное
    // попадание и громко логируем (LogWarning), чтобы инверсия оставалась на виду, а не тихо лечилась.
    // hitDistanceMm — дистанция до грани стены вдоль луча (для DBG); viaMirror — попадание зеркальным лучом.
    private static ElementId ResolveByWallRay(
        XYZ midpoint, IList<XYZ> points, Room room, IReadOnlyList<AxisTarget> wallAxes,
        out double hitDistanceMm, out bool viaMirror, ILogger? logger)
    {
        hitDistanceMm = 0;
        viaMirror = false;

        // Winding-сопоставление по подхорде тесселляции вокруг середины: для дуг полная хорда
        // не совпадает ни с одним ребром полигона (полигон — ломаная по точкам тесселляции).
        int middle = (points.Count - 1) / 2;

        if (points[0].IsAlmostEqualTo(points[^1]) || points[middle].IsAlmostEqualTo(points[middle + 1]))
        {
            return ElementId.InvalidElementId;
        }

        if (!GeometryHelper.TryResolveOutwardNormalByWinding(
                Line.CreateBound(points[middle], points[middle + 1]),
                room,
                DimensionThresholds.RoomPolygonProbeMm,
                out XYZ outward))
        {
            logger?.LogDebug(
                "[DEBUG-ray] no-normal: lenMm={Len}",
                UnitManager.FootToWholeMm(points[^1].DistanceTo(points[0])));
            return ElementId.InvalidElementId;
        }

        var axes = new List<RayAxis>(wallAxes.Count);

        foreach (AxisTarget wall in wallAxes)
        {
            axes.Add(new RayAxis(
                TopologyXyz.ToTopologyPoint(wall.Start),
                TopologyXyz.ToTopologyPoint(wall.Direction),
                wall.Length,
                wall.HalfWidth));
        }

        double maxFaceDistance = UnitManager.MmToFoot(DimensionThresholds.BoundaryIdRayMaxMm);
        TopologyPoint rayOrigin = TopologyXyz.ToTopologyPoint(midpoint);
        TopologyPoint rayDirection = TopologyXyz.ToTopologyPoint(outward);
        int index = RayCast.NearestFaceAxis(
            rayOrigin,
            rayDirection,
            axes,
            maxFaceDistance,
            Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0),
            ParallelEpsilon,
            out double faceDistance,
            out int perpendicularAxes,
            out double nearestFaceDistance);

        if (index >= 0)
        {
            hitDistanceMm = UnitManager.FootToWholeMm(faceDistance);
            return wallAxes[index].Id;
        }

        // Двойной fallback: зеркальный луч в противоположную сторону. outwardMm ≈ 0 при верном
        // направлении (своя стена); oppositeMm ≈ 0 при инверсии знака winding. Принимаем зеркальное
        // попадание, только если прямое направление не нашло рядом ничего похожего на стену —
        // nearestFaceDistance (без допуска) минимум в BoundaryIdRayMirrorMinRatio раз дальше зеркального
        // попадания. Иначе это могла быть просто соседняя стена по другую сторону, а не инверсия знака.
        int mirrorIndex = RayCast.NearestFaceAxis(
            rayOrigin,
            rayDirection.Negate(),
            axes,
            maxFaceDistance,
            Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0),
            ParallelEpsilon,
            out double mirrorFaceDistance,
            out _,
            out double oppositeFace);

        if (mirrorIndex >= 0
            && nearestFaceDistance >= mirrorFaceDistance * DimensionThresholds.BoundaryIdRayMirrorMinRatio)
        {
            viaMirror = true;
            hitDistanceMm = UnitManager.FootToWholeMm(mirrorFaceDistance);

            logger?.LogWarning(
                "[DEBUG-ray] winding-инверсия: id={ElementId} hitMm={HitMm}",
                wallAxes[mirrorIndex].Id,
                hitDistanceMm);

            return wallAxes[mirrorIndex].Id;
        }

        logger?.LogDebug(
            "[DEBUG-ray] miss: lenMm={Len} axes={Axes} perp={Perp} outwardMm={Outward} oppositeMm={Opposite}",
            UnitManager.FootToWholeMm(points[^1].DistanceTo(points[0])),
            wallAxes.Count,
            perpendicularAxes,
            double.IsPositiveInfinity(nearestFaceDistance) ? -1 : UnitManager.FootToWholeMm(nearestFaceDistance),
            double.IsPositiveInfinity(oppositeFace) ? -1 : UnitManager.FootToWholeMm(oppositeFace));

        return ElementId.InvalidElementId;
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


    // Сводка IsOpen() по IFC-петлям комнаты: любая открытая петля (внешняя или дыра) → разомкнут.
    private sealed class IfcClosureLog
    {
        private readonly StringBuilder _closed = new();
        private readonly StringBuilder _open = new();
        private readonly StringBuilder _empty = new();
        private int _closedCount;
        private int _openCount;
        private int _emptyCount;

        public void Record(Room room, IList<CurveLoop> loops)
        {
            if (loops.Count == 0)
            {
                _emptyCount++;
                AppendRoomNumber(_empty, room);
                return;
            }

            foreach (CurveLoop loop in loops)
            {
                if (loop.IsOpen())
                {
                    _openCount++;
                    AppendRoomNumber(_open, room);
                    return;
                }
            }

            _closedCount++;
            AppendRoomNumber(_closed, room);
        }

        public void Write(ILogger? logger)
        {
            if (_closedCount > 0)
            {
                logger?.LogDebug("room-ifc замкнуты {Count}: {Numbers}", _closedCount, _closed);
            }

            if (_openCount > 0)
            {
                logger?.LogDebug("room-ifc разомкнуты {Count}: {Numbers}", _openCount, _open);
            }

            if (_emptyCount > 0)
            {
                logger?.LogDebug("room-ifc без контура {Count}: {Numbers}", _emptyCount, _empty);
            }
        }

        private static void AppendRoomNumber(StringBuilder ids, Room room)
        {
            if (ids.Length > 0)
            {
                _ = ids.Append(',');
            }

            string number = room.Number;
            _ = ids.Append('№').Append(string.IsNullOrWhiteSpace(number) ? room.Id.ToString() : number);
        }
    }
}
