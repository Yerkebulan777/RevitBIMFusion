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


    public static List<RoomLine> CollectBoundaryLines(IEnumerable<Room> rooms, ViewPlan view, ILogger? logger = null)
    {
        Document doc = view.Document;

        var segments = new List<RoomBoundarySegment>(1000);
        var weightCache = new Dictionary<ElementId, BoundaryWeight>();
        var holeWeightCache = new Dictionary<ElementId, BoundaryWeight>();
        var unrecognizedGroups = new HashSet<string>(StringComparer.Ordinal);

        int unresolved = 0;

        foreach (Room room in rooms)
        {
            unresolved += ProcessRoom(room, doc, view, weightCache, holeWeightCache, unrecognizedGroups, segments);
        }

        if (unrecognizedGroups.Count > 0)
        {
            string groups = string.Join(", ", unrecognizedGroups.OrderBy(static group => group));
            logger?.LogWarning("Неопознанные «Группа модели» ({Count}): {Groups}", unrecognizedGroups.Count, groups);
        }

        List<RoomLine> finishLines = RoomOffsetLineBuilder.Build(segments, view, logger);
        List<RoomLine> mergedLines = RoomLineMerger.MergeLines(finishLines, logger);
        List<RoomLine> offsetLines = RoomOffsetLineBuilder.ApplyOffset(mergedLines, logger);

        logger?.LogDebug(
            "room-границы: сегментов {Raw} → finish {Finish} → merge {Merged}; без id {Unresolved}",
            segments.Count,
            finishLines.Count,
            mergedLines.Count,
            unresolved);

        return RoomBoundaryFilter.Apply(offsetLines, logger);
    }

    // Двухфазный обход IFC-петель: (1) ElementId + тесселляция + площадь → внешний = max |area|;
    // (2) вес: дыра → RoomHole/Invisible по видимости; внешний → Resolve + кэш группы.
    // Возвращает число неопознанных граней (для лога).
    private static int ProcessRoom(
        Room room,
        Document doc,
        View view,
        Dictionary<ElementId, BoundaryWeight> weightCache,
        Dictionary<ElementId, BoundaryWeight> holeWeightCache,
        HashSet<string> unrecognizedGroups,
        List<RoomBoundarySegment> segments)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true);

        List<MatchCandidate> candidates = BuildMatchCandidates(room);
        var loopBuffers = new List<LoopBuffer>(curveLoops.Count);
        int unresolved = 0;

        foreach (CurveLoop curveLoop in curveLoops)
        {
            // На петлю, не на комнату: петли независимы (внешний контур + отдельная петля-дыра
            // у колонны/шахты) — подстановка id через границу петель приписала бы кусок дыры
            // последней опознанной грани внешнего контура, физически с ней не связанной.
            ElementId lastResolvedId = ElementId.InvalidElementId;
            var polygon = new List<XYZ>();
            var curves = new List<CurvePayload>();

            foreach (Curve curve in curveLoop)
            {
                IList<XYZ> points = curve.Tessellate();
                XYZ midpoint = curve.Evaluate(0.5, true);
                ElementId elementId = ResolveElementId(midpoint, candidates);

                if (elementId == ElementId.InvalidElementId)
                {
                    elementId = lastResolvedId;
                    unresolved++;
                }
                else
                {
                    lastResolvedId = elementId;
                }

                curves.Add(new CurvePayload(elementId, points));
                AppendPolygonPoints(points, polygon);
            }

            loopBuffers.Add(new LoopBuffer(curves, polygon, AbsPolygonArea(polygon)));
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
            LoopBuffer buffer = loopBuffers[idx];
            bool isHole = idx != outerIndex;

            foreach (CurvePayload curve in buffer.Curves)
            {
                BoundaryWeight weight = isHole
                    ? ResolveHoleWeight(curve.ElementId, doc, view, holeWeightCache)
                    : ResolveWeight(curve.ElementId, doc, view, weightCache, unrecognizedGroups);

                AddSegments(room, curve.ElementId, weight, curve.Points, segments);
            }

            if (buffer.Polygon.Count >= 3)
            {
                polygonLoops.Add(buffer.Polygon);
            }
        }

        if (polygonLoops.Count > 0)
        {
            // После обхода петель, а не до: полигон нужен только позже, при Build finish (ResolveRoomSideNormal).
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        return unresolved;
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
        if (elementId == ElementId.InvalidElementId)
        {
            return BoundaryWeight.Invisible;
        }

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


    private static double AbsPolygonArea(List<XYZ> polygon)
    {
        if (polygon.Count < 3)
        {
            return 0;
        }

        var points = new List<TopologyPoint>(polygon.Count);

        foreach (XYZ point in polygon)
        {
            points.Add(TopologyXyz.ToTopologyPoint(point));
        }

        return Math.Abs(PlanarMath.SignedArea(points));
    }


    private readonly record struct CurvePayload(ElementId ElementId, IList<XYZ> Points);

    private readonly record struct LoopBuffer(List<CurvePayload> Curves, List<XYZ> Polygon, double AbsArea);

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
