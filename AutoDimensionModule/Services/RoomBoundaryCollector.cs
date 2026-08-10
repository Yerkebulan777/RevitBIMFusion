using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Помещения и finish-границы: сбор (с весом каждой грани) → offset → жадный merge
/// сквозь комнаты на офсетнутых линиях (RoomLineMerger) → единственный отсев по весу/дублям.</summary>
public static class RoomBoundaryCollector
{
    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly double _elementMatchTolerance = UnitManager.MmToFoot(DimensionThresholds.ElementMatchToleranceMm);

    /// <summary>Валидные помещения уровня: размещённые, Area &gt; 0, по убыванию площади.</summary>
    public static List<Room> GetRoomsOnLevel(ViewPlan view)
    {
        Document doc = view.Document;
        var rooms = new List<Room>();

        if (view.GenLevel is null)
        {
            return rooms;
        }

        FilteredElementCollector collector = new FilteredElementCollector(doc)
            .OfClass(typeof(SpatialElement)).WherePasses(new RoomFilter())
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id));

        foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
        {
            if (spatialElement is Room { Location: LocationPoint, Area: > 0 } room)
            {
                rooms.Add(room);
            }
        }

        // Большие первыми: их границы — опорные до фильтра малых.
        rooms.Sort(static (left, right) => right.Area.CompareTo(left.Area));

        return rooms;
    }


    /// <summary>Сбор finish-границ всех помещений (вес грани — сразу) → offset каждой грани
    /// (своей комнатой) → жадный merge офсетнутых линий сквозь все комнаты → отсев.</summary>
    public static List<RoomLine> Collect(IEnumerable<Room> rooms, ViewPlan view, ILogger? logger = null)
    {
        Document doc = view.Document;

        var segments = new List<RoomBoundarySegment>(1000);
        var weightCache = new Dictionary<ElementId, BoundaryWeight>();
        var unrecognizedGroups = new HashSet<string>(StringComparer.Ordinal);
        int unresolved = 0;

        foreach (Room room in rooms)
        {
            unresolved += ProcessRoom(room, doc, view, weightCache, unrecognizedGroups, segments);
        }

        if (unrecognizedGroups.Count > 0)
        {
            logger?.LogWarning(
                "Неопознанные «Группа модели» ({Count}): {Groups}",
                unrecognizedGroups.Count,
                string.Join(", ", unrecognizedGroups.OrderBy(static group => group)));
        }

        // Порядок: offset → merge → отсев. Отсеивать до merge нельзя — выброшенная грань оставляет в
        // ряду дыру, и если элемент шире моста (FinishBoundaryMergeGapMm), ряд разваливается на куски.
        List<RoomLine> offsetLines = RoomOffsetLineBuilder.Build(segments, logger);

        List<RoomLine> mergedLines = RoomLineMerger.MergeOffsetLines(offsetLines, logger);

        logger?.LogInformation(
            "room-границы: сегментов {RawCount}, линий после merge {Merged}; без id {Unresolved}",
            segments.Count,
            mergedLines.Count,
            unresolved);

        return RoomBoundaryFilter.Apply(mergedLines, logger);
    }


    // Обход всех CurveLoop одной комнаты: привязка ElementId (с подстановкой последнего валидного),
    // тесселляция в сегменты с весом, сбор полигонов для inward-нормали. Возвращает число
    // неопознанных граней (для лога).
    private static int ProcessRoom(
        Room room,
        Document doc,
        View view,
        Dictionary<ElementId, BoundaryWeight> weightCache,
        HashSet<string> unrecognizedGroups,
        List<RoomBoundarySegment> segments)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true);

        if (curveLoops.Count == 0)
        {
            return 0;
        }

        List<MatchCandidate> candidates = BuildMatchCandidates(room);
        var polygonLoops = new List<List<XYZ>>(curveLoops.Count);
        int unresolved = 0;

        foreach (CurveLoop curveLoop in curveLoops)
        {
            // На петлю, не на комнату: петли независимы (внешний контур + отдельная петля-дыра
            // у колонны/шахты) — подстановка id через границу петель приписала бы кусок дыры
            // последней опознанной грани внешнего контура, физически с ней не связанной.
            ElementId lastResolvedId = ElementId.InvalidElementId;
            var polygon = new List<XYZ>();

            foreach (Curve curve in curveLoop)
            {
                // Одна тесселляция на кривую — она же идёт и в сегменты, и в полигон комнаты;
                // раньше каждая кривая тесселировалась дважды (второй раз в RegisterRoomPolygon).
                IList<XYZ> points = curve.Tessellate();
                ElementId elementId = ResolveElementId(curve.Evaluate(0.5, true), candidates);

                if (elementId == ElementId.InvalidElementId)
                {
                    // Контур обходится по порядку, поэтому неопознанный кусок — почти всегда
                    // продолжение предыдущей грани (скос, добор, стык). Без подстановки такая
                    // грань шла мимо категориального отсева и оставалась в индексе shared-стен
                    // как «ничей» элемент.
                    unresolved++;
                    elementId = lastResolvedId;
                }
                else
                {
                    lastResolvedId = elementId;
                }

                AddSegments(
                    room,
                    elementId,
                    ResolveWeight(elementId, doc, view, weightCache, unrecognizedGroups),
                    points,
                    segments);
                AppendPolygonPoints(points, polygon);
            }

            if (polygon.Count >= 3)
            {
                polygonLoops.Add(polygon);
            }
        }

        if (polygonLoops.Count > 0)
        {
            // После обхода петель, а не до: полигон нужен только позже, в offset (ResolveRoomSideNormal).
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        return unresolved;
    }


    // Вес элемента считается один раз на ElementId: doc.GetElement + чтение параметра — самая дорогая
    // часть сбора, а один элемент образует десятки тесселированных граней.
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


    /// <summary>Грань-кандидат сопоставления: кривая + её ограничивающая сфера (центр — середина
    /// кривой, радиус — до самой дальней точки тесселляции, обе лежат на кривой).</summary>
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
