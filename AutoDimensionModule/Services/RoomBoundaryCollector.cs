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
    private static readonly double _elementMatchTolerance = UnitManager.MmToFoot(DimensionThresholds.ElementMatchToleranceMm);

    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private const double ParallelEpsilon = 1e-9;

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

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


    // Стадии 2 → 4 (Finish → локальный merge (03) → Offset (04)). Снимок Offset (05), hole-пары +
    // shared/вложенные (06) и финальный отсев+дотяг (07) — в оркестраторе (PlanDimensionCoordinator).
    public static RoomEarlyStages CollectBoundaryLines(IEnumerable<Room> rooms, ViewPlan view, DimLog log)
    {
        List<AxisTarget> wallAxes = RoomLineWallExtender.CollectWallAxes(view);

        var roomSegments = new List<RoomBoundarySegment>(100);
        var finishLines = new List<RoomLine>(100);
        var localMerged = new List<RoomLine>(100);
        var invisibleHints = new Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint>();

        foreach (Room room in rooms)
        {
            CollectOneRoom(room, view, wallAxes, roomSegments, finishLines, localMerged, invisibleHints, log);
        }

        List<RoomLine> offsetLines = RoomOffsetLineBuilder.ApplyOffset(localMerged, log);

        return new RoomEarlyStages(finishLines, localMerged, offsetLines);
    }

    private static void CollectOneRoom(
        Room room,
        ViewPlan view,
        IReadOnlyList<AxisTarget> wallAxes,
        List<RoomBoundarySegment> roomSegments,
        List<RoomLine> finishLines,
        List<RoomLine> localMerged,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> invisibleHints,
        DimLog log)
    {
        roomSegments.Clear();
        log.BeginRoom(room);

        IfcKind ifc = ProcessRoom(room, view, wallAxes, roomSegments, invisibleHints, log);

        // Стадия 02 забирает полный контур комнаты, без отсева по видимости. Дотяг коллинеарных
        // разрывов — до локального merge, чтобы мост был виден на 02. Угол Г — на 03, после merge.
        List<RoomLine> roomFinish = RoomOffsetLineBuilder.Build(roomSegments, log);
        RoomFinishClosure finishClosure = RoomFinishGapCloser.Close(roomFinish);
        finishLines.AddRange(finishClosure.Lines);
        log.FinishClosure(finishClosure.GapBridges);

        // Стадия 03: жадный merge внутри комнаты, только коллинеарная склейка
        // (перпендикулярные углы не дотягиваются). Чисто Invisible остаются
        // на снимках 03/04 (в малой комнате — без участия в локальном merge)
        // и доживают до шага 8 (`Invisible always`).
        List<RoomLine> roomLocal = RoomLineMerger.MergeInsideRoom(finishClosure.Lines);
        localMerged.AddRange(roomLocal);

        log.FinishRoom(
            roomSegments.Count,
            roomFinish.Count,
            roomLocal.Count,
            emptyIfc: ifc == IfcKind.Empty,
            openIfc: ifc == IfcKind.Open);
    }

    // Двухфазный обход IFC-петель: (0) закрытие разрывов (вставка / угол / середина) до ElementId;
    // (1) тесселляция + полигон + прямое сопоставление ElementId по
    // середине кривой; площадь → внешний = max |area|; полигон регистрируется (RegisterRoomPolygon),
    // после чего доступна сторона помещения. (2) неопознанные кривые длиннее BoundaryIdRayMinLengthMm —
    // луч наружу (из той же winding-нормали, что у finish-линий) до ближайшей стены; промах при длине
    // ≥ BoundaryIdRayMinLengthMm берёт предыдущий валидный ElementId той же петли (замкнуто на первую).
    // Иначе без ElementId → вес Invisible → отсев на шаге 8.
    private enum IfcKind { Closed, Open, Empty }

    private static IfcKind ProcessRoom(
        Room room,
        View view,
        IReadOnlyList<AxisTarget> wallAxes,
        List<RoomBoundarySegment> segments,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> invisibleHints,
        DimLog log)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true) ?? Array.Empty<CurveLoop>();

        IfcKind ifc = ClassifyIfc(curveLoops, log);

        List<MatchCandidate> candidates = BuildMatchCandidates(room);

        var loopBuffers = new List<(List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();

            var curves = new List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)>();

            // Стадия 02 рисует ровно эти кривые: всё, что не попало в curves, оставляет в контуре
            // разрыв. Меряем его по цепочке оставленных кривых (последняя замыкается на первую).
            XYZ? firstKeptStart = null;
            XYZ? lastKeptEnd = null;

            (List<Curve> Curves, int Inserted, int Corners, int Collinear) = RoomIfcLoopCloser.Close(curveLoop);
            log.IfcGaps(Inserted, Corners, Collinear);

            foreach (Curve curve in Curves)
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);

                double lengthMm = UnitManager.FootToWholeMm(curve.ApproximateLength);
                XYZ midpoint = curve.Evaluate(0.5, true);
                ElementId directId = ResolveElementId(midpoint, candidates);

                if (lengthMm < DimensionThresholds.PreMergeMinSegmentLengthMm)
                {
                    log.ShortCulled();
                    continue;
                }

                if (lastKeptEnd is not null)
                {
                    MeasureGap(lastKeptEnd, curve.GetEndPoint(0), log);
                }

                firstKeptStart ??= curve.GetEndPoint(0);
                lastKeptEnd = curve.GetEndPoint(1);

                curves.Add((directId, points, midpoint, lengthMm));
            }

            if (firstKeptStart is not null && lastKeptEnd is not null)
            {
                MeasureGap(lastKeptEnd, firstKeptStart, log);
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
            (List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> curves, _, _) = loopBuffers[idx];

            bool isHole = idx != outerIndex;

            var resolvedIds = new ElementId[curves.Count];
            for (int curveIndex = 0; curveIndex < curves.Count; curveIndex++)
            {
                (ElementId directId, IList<XYZ> points, XYZ midpoint, double lengthMm) = curves[curveIndex];
                resolvedIds[curveIndex] = ResolveCurveElementId(directId, lengthMm, midpoint, points, room, wallAxes, log);
            }

            InheritPreviousElementIds(curves, resolvedIds, log);

            for (int curveIndex = 0; curveIndex < curves.Count; curveIndex++)
            {
                (ElementId _, IList<XYZ> points, XYZ midpoint, double lengthMm) = curves[curveIndex];
                ElementId resolvedId = resolvedIds[curveIndex];

                if (resolvedId == ElementId.InvalidElementId)
                {
                    log.NoId(lengthMm, midpoint);
                }

                BoundaryWeight weight = ResolveWeight(resolvedId, view, isHole, invisibleHints, log);

                // Контур 02 DIM Finish показывает грань как есть — отсева по видимости на шаге 2 нет.
                AddSegments(room, resolvedId, weight, points, segments);
            }
        }

        return ifc;
    }

    // Сводка IsOpen() по IFC-петлям комнаты: любая открытая петля (внешняя или дыра) → разомкнут.
    private static IfcKind ClassifyIfc(IList<CurveLoop> loops, DimLog log)
    {
        if (loops.Count == 0)
        {
            log.IfcEmpty();
            return IfcKind.Empty;
        }

        foreach (CurveLoop loop in loops)
        {
            if (loop.IsOpen())
            {
                log.IfcOpen();
                return IfcKind.Open;
            }
        }

        log.IfcClosed();
        return IfcKind.Closed;
    }


    private static ElementId ResolveCurveElementId(
        ElementId directId,
        double lengthMm,
        XYZ midpoint,
        IList<XYZ> points,
        Room room,
        IReadOnlyList<AxisTarget> wallAxes,
        DimLog log)
    {
        if (directId != ElementId.InvalidElementId)
        {
            return directId;
        }

        if (lengthMm <= DimensionThresholds.BoundaryIdRayMinLengthMm)
        {
            return ElementId.InvalidElementId;
        }

        ElementId rayId = ResolveByWallRay(midpoint, points, room, wallAxes, out bool viaMirror, log);

        if (rayId == ElementId.InvalidElementId)
        {
            return ElementId.InvalidElementId;
        }

        log.RayResolved();
        if (viaMirror)
        {
            log.RayInverted();
        }

        return rayId;
    }


    // Замкнутая петля: «предыдущий» у первой кривой — последний валидный id той же петли.
    // Короче BoundaryIdRayMinLengthMm (100 мм) не наследуют — их всё равно снимет шаг 2 / 7.
    private static void InheritPreviousElementIds(
        List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> curves,
        ElementId[] resolvedIds,
        DimLog log)
    {
        ElementId previousId = ElementId.InvalidElementId;
        for (int index = resolvedIds.Length - 1; index >= 0; index--)
        {
            if (resolvedIds[index] != ElementId.InvalidElementId)
            {
                previousId = resolvedIds[index];
                break;
            }
        }

        for (int index = 0; index < resolvedIds.Length; index++)
        {
            if (resolvedIds[index] == ElementId.InvalidElementId
                && curves[index].LengthMm >= DimensionThresholds.BoundaryIdRayMinLengthMm
                && previousId != ElementId.InvalidElementId)
            {
                resolvedIds[index] = previousId;
                log.PrevInherited();
            }

            if (resolvedIds[index] != ElementId.InvalidElementId)
            {
                previousId = resolvedIds[index];
            }
        }
    }


    // Разрыв цепочки finish-кривых (стадия 02): всё, что дальше 1 мм, — дыра в контуре помещения.
    private static void MeasureGap(XYZ from, XYZ to, DimLog log)
    {
        double gapMm = UnitManager.FootToWholeMm(from.DistanceTo(to));

        if (gapMm <= 1.0)
        {
            return;
        }

        log.ContourGap(gapMm);
    }


    // Дыра: разделитель → Invisible (иначе стал бы RoomHole); видим → RoomHole, иначе Invisible.
    // Причина Invisible копится в DimLog и пишется одной строкой на комнату.
    private static BoundaryWeight ResolveWeight(
        ElementId elementId,
        View view,
        bool isHole,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> hints,
        DimLog log)
    {
        Element? element = view.Document.GetElement(elementId);

        if (element is null && elementId != ElementId.InvalidElementId && !hints.ContainsKey(elementId))
        {
            log.MissingBoundaryElement(elementId);
        }

        BoundaryWeight weight;
        if (!isHole)
        {
            weight = BoundaryWeightResolver.Resolve(element, view, log);
        }
        else if (element?.Category?.Id == _roomSeparationCategoryId
                 || element is null
                 || !view.IsElementVisibleInView(element))
        {
            weight = BoundaryWeight.Invisible;
        }
        else
        {
            return BoundaryWeight.RoomHole;
        }

        if (weight == BoundaryWeight.Invisible)
        {
            BoundaryWeightResolver.InvisibleHint hint = DescribeInvisibleCached(element, elementId, view, hints);
            log.InvisibleWeight(elementId, hint.Reason, hint.WidthMm, hint.Group);
        }

        return weight;
    }

    private static BoundaryWeightResolver.InvisibleHint DescribeInvisibleCached(
        Element? element,
        ElementId elementId,
        View view,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> hints)
    {
        if (hints.TryGetValue(elementId, out BoundaryWeightResolver.InvisibleHint hint))
        {
            return hint;
        }

        hint = BoundaryWeightResolver.DescribeInvisible(element, elementId, view);
        hints[elementId] = hint;
        return hint;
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

                // Верхняя оценка расстояния от середины до любой точки кривой (полудлина) — для
                // арифметического отсева кандидатов в ResolveElementId, без тесселляции здесь.
                candidates.Add(new MatchCandidate(curve, segment.ElementId, center, curve.ApproximateLength * 0.5));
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
    private static ElementId ResolveByWallRay(
        XYZ midpoint, IList<XYZ> points, Room room, IReadOnlyList<AxisTarget> wallAxes,
        out bool viaMirror, DimLog log)
    {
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
        var rayOrigin = TopologyXyz.ToTopologyPoint(midpoint);
        var rayDirection = TopologyXyz.ToTopologyPoint(outward);
        int index = RayCast.NearestFaceAxis(
            rayOrigin,
            rayDirection,
            axes,
            maxFaceDistance,
            Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0),
            ParallelEpsilon,
            out _,
            out double nearestFaceDistance);

        if (index >= 0)
        {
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
            out _);

        if (mirrorIndex >= 0
            && nearestFaceDistance >= mirrorFaceDistance * DimensionThresholds.BoundaryIdRayMirrorMinRatio)
        {
            viaMirror = true;

            log.Logger?.LogWarning(
                "[DEBUG-ray] winding inverted {Room}: id={ElementId} hit={HitMm} mm",
                log.RoomLabel,
                wallAxes[mirrorIndex].Id,
                UnitManager.FootToWholeMm(mirrorFaceDistance));

            return wallAxes[mirrorIndex].Id;
        }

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
}
