using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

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


    // Стадии 2 → 4 (Finish → локальный merge (03) → Offset (04)). Общий merge между комнатами (05),
    // hole-пары + shared/вложенные (06) и финальный отсев+дотяг (07) — вне этого метода, в оркестраторе
    // (PlanDimensionCoordinator), потому что Offset теперь идёт до общего merge, а не после.
    public static RoomEarlyStages CollectBoundaryLines(
        IEnumerable<Room> rooms, ViewPlan view, IList<Element> collected, ILogger? logger = null)
    {
        var weightCache = new Dictionary<ElementId, (BoundaryWeight Weight, bool IsVisible)>();
        var unrecognizedGroups = new HashSet<string>(StringComparer.Ordinal);
        var seenBoundaryIds = new HashSet<ElementId>();
        List<AxisTarget> wallAxes = RoomLineWallExtender.CollectWallAxes(view);

        var finishLines = new List<RoomLine>();
        var localMerged = new List<RoomLine>();
        var roomSegments = new List<RoomBoundarySegment>(64);
        var shortIds = new StringBuilder();
        var rayIds = new StringBuilder();
        var prevIds = new StringBuilder();
        var gapIds = new StringBuilder();
        var invisibleIds = new StringBuilder();
        var roomPasses = new StringBuilder();
        var ifcClosure = new IfcClosureLog();
        var totals = new RoomPassCounters();
        var roomPass = new RoomPassCounters();
        bool logDebug = logger?.IsEnabled(LogLevel.Debug) == true;

        foreach (Room room in rooms)
        {
            CollectOneRoom(
                room,
                view,
                logger,
                logDebug,
                weightCache,
                unrecognizedGroups,
                wallAxes,
                seenBoundaryIds,
                ifcClosure,
                roomSegments,
                shortIds,
                rayIds,
                prevIds,
                gapIds,
                invisibleIds,
                roomPasses,
                finishLines,
                localMerged,
                totals,
                roomPass);
        }

        ifcClosure.Write(logger);
        if (totals.GapInserted > 0 || totals.GapCorners > 0 || totals.GapCollinear > 0)
        {
            logger?.LogDebug(
                "IFC gaps: inserted {Inserted}, corners {Corners}, collinear {Collinear}",
                totals.GapInserted,
                totals.GapCorners,
                totals.GapCollinear);
        }

        if (roomPasses.Length > 0)
        {
            logger?.LogDebug("Per-room pipeline:{Passes}", roomPasses);
        }

        LogCollectedWallsWithoutBoundary(collected, seenBoundaryIds, logger);

        if (unrecognizedGroups.Count > 0)
        {
            string groups = string.Join(", ", unrecognizedGroups.OrderBy(static group => group));
            logger?.LogWarning("Unrecognized model group ({Count}): {Groups}", unrecognizedGroups.Count, groups);
        }

        List<RoomLine> offsetLines = RoomOffsetLineBuilder.ApplyOffset(localMerged, logger);

        logger?.LogDebug(
            "room-boundaries: {Raw} segments → {Finish} finish (02) → {Local} local merge (03); no id {NoId}; ray {Ray} (inverted {Inverted}); prev {Prev}; short <{MinMm} mm {ShortCulled}; invisible {InvisibleCulled}; contour gaps {Gaps} (max {MaxGapMm} mm)",
            totals.SegmentCount,
            finishLines.Count,
            localMerged.Count,
            totals.NoId,
            totals.RayResolved,
            totals.RayInverted,
            totals.PrevInherited,
            (int)DimensionThresholds.PreMergeMinSegmentLengthMm,
            totals.ShortCulled,
            totals.InvisibleCulled,
            totals.ContourGaps,
            (int)Math.Round(totals.MaxGapMm));

        return new RoomEarlyStages(finishLines, localMerged, offsetLines, totals.CornerHits, totals.CornerStubs);
    }

    private sealed class RoomPassCounters
    {
        public int NoId;
        public int ShortCulled;
        public int InvisibleCulled;
        public int RayResolved;
        public int RayInverted;
        public int PrevInherited;
        public int GapInserted;
        public int GapCorners;
        public int GapCollinear;
        public int ContourGaps;
        public double MaxGapMm;
        public int CornerHits;
        public int CornerStubs;
        public int SegmentCount;

        public void Clear()
        {
            NoId = 0;
            ShortCulled = 0;
            InvisibleCulled = 0;
            RayResolved = 0;
            RayInverted = 0;
            PrevInherited = 0;
            GapInserted = 0;
            GapCorners = 0;
            GapCollinear = 0;
            ContourGaps = 0;
            MaxGapMm = 0;
            CornerHits = 0;
            CornerStubs = 0;
            SegmentCount = 0;
        }

        public void Add(RoomPassCounters other)
        {
            NoId += other.NoId;
            ShortCulled += other.ShortCulled;
            InvisibleCulled += other.InvisibleCulled;
            RayResolved += other.RayResolved;
            RayInverted += other.RayInverted;
            PrevInherited += other.PrevInherited;
            GapInserted += other.GapInserted;
            GapCorners += other.GapCorners;
            GapCollinear += other.GapCollinear;
            ContourGaps += other.ContourGaps;
            MaxGapMm = Math.Max(MaxGapMm, other.MaxGapMm);
            CornerHits += other.CornerHits;
            CornerStubs += other.CornerStubs;
            SegmentCount += other.SegmentCount;
        }
    }

    private static void CollectOneRoom(
        Room room,
        ViewPlan view,
        ILogger? logger,
        bool logDebug,
        Dictionary<ElementId, (BoundaryWeight Weight, bool IsVisible)> weightCache,
        HashSet<string> unrecognizedGroups,
        IReadOnlyList<AxisTarget> wallAxes,
        HashSet<ElementId> seenBoundaryIds,
        IfcClosureLog ifcClosure,
        List<RoomBoundarySegment> roomSegments,
        StringBuilder shortIds,
        StringBuilder rayIds,
        StringBuilder prevIds,
        StringBuilder gapIds,
        StringBuilder invisibleIds,
        StringBuilder roomPasses,
        List<RoomLine> finishLines,
        List<RoomLine> localMerged,
        RoomPassCounters totals,
        RoomPassCounters roomPass)
    {
        roomSegments.Clear();
        _ = shortIds.Clear();
        _ = rayIds.Clear();
        _ = prevIds.Clear();
        _ = gapIds.Clear();
        _ = invisibleIds.Clear();
        roomPass.Clear();

        string roomLabel = RoomLineLog.FormatRoomNumber(room);
        IfcKind ifc = ProcessRoom(
            room,
            roomLabel,
            view,
            logger,
            weightCache,
            unrecognizedGroups,
            wallAxes,
            roomSegments,
            rayIds,
            prevIds,
            shortIds,
            gapIds,
            seenBoundaryIds,
            ifcClosure,
            roomPass);

        // Стадия 02 забирает полный контур комнаты, без отсева по видимости.
        List<RoomLine> roomFinish = RoomOffsetLineBuilder.Build(roomSegments, logger);
        finishLines.AddRange(roomFinish);

        // Стадия 03: жадный merge внутри комнаты. Малая комната (< 10 м²) — все невидимые грани
        // снимаются сразу; иначе невидимая может стать мостом, leftover всё равно снимается.
        List<RoomLine> roomLocal = RoomLineMerger.MergeInsideRoom(
            roomFinish,
            ref roomPass.CornerHits,
            ref roomPass.CornerStubs,
            invisibleIds,
            ref roomPass.InvisibleCulled);

        localMerged.AddRange(roomLocal);
        roomPass.SegmentCount = roomSegments.Count;

        if (logDebug)
        {
            RoomLineLog.AppendRoomPass(
                roomPasses,
                roomLabel,
                roomSegments.Count,
                roomFinish.Count,
                roomLocal.Count,
                roomPass.CornerHits,
                roomPass.CornerStubs,
                roomPass.ShortCulled,
                shortIds,
                roomPass.InvisibleCulled,
                invisibleIds,
                roomPass.ContourGaps,
                gapIds,
                roomPass.RayResolved,
                rayIds,
                roomPass.PrevInherited,
                prevIds,
                roomPass.NoId,
                emptyIfc: ifc == IfcKind.Empty,
                openIfc: ifc == IfcKind.Open);
        }

        totals.Add(roomPass);
    }

    // Двухфазный обход IFC-петель: (0) закрытие разрывов (вставка / угол / середина) до ElementId;
    // (1) тесселляция + полигон + прямое сопоставление ElementId по
    // середине кривой; площадь → внешний = max |area|; полигон регистрируется (RegisterRoomPolygon),
    // после чего доступна сторона помещения. (2) неопознанные кривые длиннее BoundaryIdRayMinLengthMm —
    // луч наружу (из той же winding-нормали, что у finish-линий) до ближайшей стены; промах при длине
    // ≥ BoundaryIdRayMinLengthMm берёт предыдущий валидный ElementId той же петли (замкнуто на первую).
    // Иначе без ElementId → вес Invisible → отсев на шаге 7.
    private enum IfcKind { Closed, Open, Empty }

    private static IfcKind ProcessRoom(
        Room room,
        string roomLabel,
        View view,
        ILogger? logger,
        Dictionary<ElementId, (BoundaryWeight Weight, bool IsVisible)> weightCache,
        HashSet<string> unrecognizedGroups,
        IReadOnlyList<AxisTarget> wallAxes,
        List<RoomBoundarySegment> segments,
        StringBuilder rayIds,
        StringBuilder prevIds,
        StringBuilder shortDetails,
        StringBuilder gapDetails,
        HashSet<ElementId> seenBoundaryIds,
        IfcClosureLog ifcClosure,
        RoomPassCounters pass)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true)
            ?? Array.Empty<CurveLoop>();
        IfcKind ifc = ifcClosure.Record(room, curveLoops);

        List<MatchCandidate> candidates = BuildMatchCandidates(room);
        var holeWeightCache = new Dictionary<ElementId, (BoundaryWeight Weight, bool IsVisible)>();
        var loopBuffers = new List<(List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        Document doc = view.Document;

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();
            var curves = new List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)>();

            // Стадия 02 рисует ровно эти кривые: всё, что не попало в curves, оставляет в контуре
            // разрыв. Меряем его по цепочке оставленных кривых (последняя замыкается на первую).
            XYZ? firstKeptStart = null;
            XYZ? lastKeptEnd = null;

            foreach (Curve curve in RoomIfcLoopCloser.Close(
                curveLoop, ref pass.GapInserted, ref pass.GapCorners, ref pass.GapCollinear))
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);

                double lengthMm = UnitManager.FootToWholeMm(curve.ApproximateLength);
                XYZ midpoint = curve.Evaluate(0.5, true);
                ElementId directId = ResolveElementId(midpoint, candidates);

                if (lengthMm < DimensionThresholds.PreMergeMinSegmentLengthMm)
                {
                    pass.ShortCulled++;
                    RoomLineLog.AppendId(shortDetails, directId);

                    // И короткие сегменты — границы помещения: без пометки стена, у которой только
                    // <50 мм грань, ложно всплыла бы в room-miss.
                    if (directId != ElementId.InvalidElementId)
                    {
                        _ = seenBoundaryIds.Add(directId);
                    }

                    continue;
                }

                if (lastKeptEnd is not null)
                {
                    MeasureGap(lastKeptEnd, curve.GetEndPoint(0), gapDetails, pass);
                }

                firstKeptStart ??= curve.GetEndPoint(0);
                lastKeptEnd = curve.GetEndPoint(1);

                curves.Add((directId, points, midpoint, lengthMm));
            }

            if (firstKeptStart is not null && lastKeptEnd is not null)
            {
                MeasureGap(lastKeptEnd, firstKeptStart, gapDetails, pass);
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

            var resolvedIds = new ElementId[curves.Count];
            for (int curveIndex = 0; curveIndex < curves.Count; curveIndex++)
            {
                (ElementId directId, IList<XYZ> points, XYZ midpoint, double lengthMm) = curves[curveIndex];
                resolvedIds[curveIndex] = ResolveCurveElementId(
                    directId, lengthMm, midpoint, points, room, roomLabel, wallAxes, logger, pass, rayIds);
            }

            InheritPreviousElementIds(curves, resolvedIds, pass, prevIds);

            for (int curveIndex = 0; curveIndex < curves.Count; curveIndex++)
            {
                IList<XYZ> points = curves[curveIndex].Points;
                ElementId resolvedId = resolvedIds[curveIndex];

                if (resolvedId == ElementId.InvalidElementId)
                {
                    pass.NoId++;
                }
                else
                {
                    _ = seenBoundaryIds.Add(resolvedId);
                }

                (BoundaryWeight weight, bool isVisible) = isHole
                    ? ResolveHoleWeight(resolvedId, doc, view, holeWeightCache)
                    : ResolveWeight(resolvedId, doc, view, weightCache, unrecognizedGroups);

                // Контур 02 DIM Finish показывает грань как есть — отсева по видимости на шаге 2 нет.
                AddSegments(room, resolvedId, weight, isVisible, points, segments);
            }
        }

        return ifc;
    }


    private static ElementId ResolveCurveElementId(
        ElementId directId,
        double lengthMm,
        XYZ midpoint,
        IList<XYZ> points,
        Room room,
        string roomLabel,
        IReadOnlyList<AxisTarget> wallAxes,
        ILogger? logger,
        RoomPassCounters pass,
        StringBuilder rayIds)
    {
        if (directId != ElementId.InvalidElementId)
        {
            return directId;
        }

        if (lengthMm <= DimensionThresholds.BoundaryIdRayMinLengthMm)
        {
            return ElementId.InvalidElementId;
        }

        ElementId rayId = ResolveByWallRay(
            midpoint, points, room, roomLabel, wallAxes, out double hitMm, out bool viaMirror, logger);

        if (rayId == ElementId.InvalidElementId)
        {
            return ElementId.InvalidElementId;
        }

        pass.RayResolved++;
        if (viaMirror)
        {
            pass.RayInverted++;
        }

        RoomLineLog.AppendIdWithMm(rayIds, rayId, hitMm);
        return rayId;
    }


    // Замкнутая петля: «предыдущий» у первой кривой — последний валидный id той же петли.
    // Короче BoundaryIdRayMinLengthMm (100 мм) не наследуют — их всё равно снимет шаг 2 / 7.
    private static void InheritPreviousElementIds(
        List<(ElementId DirectId, IList<XYZ> Points, XYZ Midpoint, double LengthMm)> curves,
        ElementId[] resolvedIds,
        RoomPassCounters pass,
        StringBuilder prevIds)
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
                pass.PrevInherited++;
                RoomLineLog.AppendIdWithMm(prevIds, previousId, curves[index].LengthMm);
            }

            if (resolvedIds[index] != ElementId.InvalidElementId)
            {
                previousId = resolvedIds[index];
            }
        }
    }


    // Разрыв цепочки finish-кривых (стадия 02): всё, что дальше 1 мм, — дыра в контуре помещения.
    private static void MeasureGap(XYZ from, XYZ to, StringBuilder gapDetails, RoomPassCounters pass)
    {
        double gapMm = UnitManager.FootToWholeMm(from.DistanceTo(to));

        if (gapMm <= 1.0)
        {
            return;
        }

        pass.ContourGaps++;
        pass.MaxGapMm = Math.Max(pass.MaxGapMm, gapMm);
        RoomLineLog.AppendId(gapDetails, (int)Math.Round(gapMm) + " mm");
    }


    // Групповой вес внешнего контура + реальная видимость — один раз на ElementId
    // (GetElement + «Группа модели» + IsElementVisibleInView, всё внутри Resolve). Видимость идёт
    // дальше на сегмент (IsVisible) и в MergeNearest: чисто-невидимая группа не становится линией.
    private static (BoundaryWeight Weight, bool IsVisible) ResolveWeight(
        ElementId elementId,
        Document doc,
        View view,
        Dictionary<ElementId, (BoundaryWeight Weight, bool IsVisible)> cache,
        HashSet<string> unrecognizedGroups)
    {
        if (!cache.TryGetValue(elementId, out (BoundaryWeight Weight, bool IsVisible) resolved))
        {
            BoundaryWeight weight = BoundaryWeightResolver.Resolve(doc.GetElement(elementId), view, out bool isVisible, unrecognizedGroups);
            resolved = (weight, isVisible);
            cache[elementId] = resolved;
        }

        return resolved;
    }


    // Вес дыры — видимость, кроме линий разделения: они Invisible до проверки видимости
    // (тот же порядок, что у Resolve). Иначе видимый разделитель на внутренней петле стал бы RoomHole.
    private static (BoundaryWeight Weight, bool IsVisible) ResolveHoleWeight(
        ElementId elementId,
        Document doc,
        View view,
        Dictionary<ElementId, (BoundaryWeight Weight, bool IsVisible)> cache)
    {
        if (!cache.TryGetValue(elementId, out (BoundaryWeight Weight, bool IsVisible) resolved))
        {
            Element? element = doc.GetElement(elementId);
            if (BoundaryWeightResolver.IsRoomSeparation(element))
            {
                resolved = (BoundaryWeight.Invisible, BoundaryWeightResolver.IsVisible(element, view));
            }
            else
            {
                bool isVisible = BoundaryWeightResolver.IsVisible(element, view);
                resolved = (isVisible ? BoundaryWeight.RoomHole : BoundaryWeight.Invisible, isVisible);
            }

            cache[elementId] = resolved;
        }

        return resolved;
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
        XYZ midpoint, IList<XYZ> points, Room room, string roomLabel, IReadOnlyList<AxisTarget> wallAxes,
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
                "[DEBUG-ray] no-normal {Room}: length {Len} mm",
                roomLabel,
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
        var rayOrigin = TopologyXyz.ToTopologyPoint(midpoint);
        var rayDirection = TopologyXyz.ToTopologyPoint(outward);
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
                "[DEBUG-ray] winding inverted {Room}: id={ElementId} hit={HitMm} mm",
                roomLabel,
                wallAxes[mirrorIndex].Id,
                hitDistanceMm);

            return wallAxes[mirrorIndex].Id;
        }

        logger?.LogDebug(
            "[DEBUG-ray] miss {Room}: length {Len} mm, axes={Axes}, perp={Perp}, outward={Outward} mm, opposite={Opposite} mm",
            roomLabel,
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
    private static void AddSegments(Room room, ElementId elementId, BoundaryWeight weight, bool isVisible, IList<XYZ> points, List<RoomBoundarySegment> segments)
    {
        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            XYZ start = points[idx];
            XYZ end = points[idx + 1];

            if (start.IsAlmostEqualTo(end))
            {
                continue;
            }

            segments.Add(new RoomBoundarySegment(room, elementId, weight, isVisible, Line.CreateBound(start, end)));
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

        RoomLineLog.LogIds(logger, "room-miss not a room boundary", count, missing);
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

        public IfcKind Record(Room room, IList<CurveLoop> loops)
        {
            if (loops.Count == 0)
            {
                _emptyCount++;
                AppendRoomNumber(_empty, room);
                return IfcKind.Empty;
            }

            foreach (CurveLoop loop in loops)
            {
                if (loop.IsOpen())
                {
                    _openCount++;
                    AppendRoomNumber(_open, room);
                    return IfcKind.Open;
                }
            }

            _closedCount++;
            AppendRoomNumber(_closed, room);
            return IfcKind.Closed;
        }

        public void Write(ILogger? logger)
        {
            if (_closedCount > 0)
            {
                logger?.LogDebug("IFC closed {Count}: {Numbers}", _closedCount, _closed);
            }

            if (_openCount > 0)
            {
                logger?.LogDebug("IFC open {Count}: {Numbers}", _openCount, _open);
            }

            if (_emptyCount > 0)
            {
                logger?.LogDebug("IFC no contour {Count}: {Numbers}", _emptyCount, _empty);
            }
        }

        private static void AppendRoomNumber(StringBuilder ids, Room room) =>
            RoomLineLog.AppendId(ids, RoomLineLog.FormatRoomNumber(room));
    }
}
