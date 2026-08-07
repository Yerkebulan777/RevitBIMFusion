using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Помещения и finish-границы: сбор → merge коллинеарных внутри комнаты → RoomBoundaryFilter.</summary>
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


    /// <summary>Сбор finish-границ всех помещений, единый merge коллинеарных сквозь комнаты, единый фильтр.</summary>
    public static List<RoomBoundarySegment> Collect(IEnumerable<Room> rooms, ViewPlan view, ILogger? logger = null)
    {
        var segments = new List<RoomBoundarySegment>(1000);
        int unresolved = 0;

        foreach (Room room in rooms)
        {
            IList<IList<BoundarySegment>>? segmentLoops = room.GetBoundarySegments(_boundaryOptions);

            BoundarySegment[] sourceSegments = [.. segmentLoops.SelectMany(static loop => loop)];

            IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true);

            if (curveLoops.Count > 0)
            {
                RegisterRoomPolygonFromCurveLoops(room, curveLoops);

                foreach (CurveLoop curveLoop in curveLoops)
                {
                    foreach (Curve curve in curveLoop)
                    {
                        ElementId elementId = ResolveElementId(curve, sourceSegments);

                        if (elementId == ElementId.InvalidElementId)
                        {
                            unresolved++;
                        }

                        AddTessellatedSegments(room, elementId, curve, segments);
                    }
                }
            }
        }

        int rawCount = segments.Count;

        List<RoomBoundarySegment> mergedSegments = MergeCollinearBoundaries(segments, view, logger);

        // TEMP (отладка): фильтр отключён, чтобы увидеть все merged-линии на плане.
        logger?.LogInformation(
            "room-границы: сегменты {RawCount}→{MergedCount} (фильтр ОТКЛЮЧЁН, отладка); без id {Unresolved}",
            rawCount,
            mergedSegments.Count,
            unresolved);

        return mergedSegments;

        /* ВОССТАНОВИТЬ ФИЛЬТР (шаг 6.7): раскомментировать блок ниже и удалить временный return выше.
        var elementCache = new Dictionary<ElementId, Element?>();

        RoomBoundaryFilter.Result filtered = RoomBoundaryFilter.Apply(mergedSegments, view, elementCache, logger);

        logger?.LogInformation(
            "room-границы: сегменты {RawCount}→{MergedCount}→{Final}; " +
            "отсев: раздел {Separation}, колонн {Column}, витраж {Curtain}, скрыт {Hidden}, тонк {Thin}, врем {Temporary}, " +
            "short {Short}, shared {SharedSmall}; утеплит {Insulation}; без id {Unresolved}",
            rawCount,
            mergedSegments.Count,
            filtered.Segments.Count,
            filtered.FilteredSeparation,
            filtered.FilteredColumn,
            filtered.FilteredCurtain,
            filtered.FilteredHidden,
            filtered.FilteredThin,
            filtered.FilteredTemporary,
            filtered.FilteredShort,
            filtered.FilteredSharedSmall,
            filtered.KeptInsulation,
            unresolved);

        return [.. filtered.Segments];
        */
    }


    // Единый merge коллинеарных finish-границ сквозь все комнаты (шаг 6.6).
    private static List<RoomBoundarySegment> MergeCollinearBoundaries(
        IReadOnlyList<RoomBoundarySegment> segments,
        ViewPlan view,
        ILogger? logger)
    {
        List<MergedLineGroup<RoomBoundarySegment>> groups = RoomLineMerger.MergeFinishBoundaries(segments, view, logger);

        var merged = new List<RoomBoundarySegment>(groups.Count);

        foreach (MergedLineGroup<RoomBoundarySegment> group in groups)
        {
            // Представитель группы — самый длинный сегмент: фильтр (6.7) судит merged-линию
            // по доминирующей части (стена с вплотную примыкающей гранью колонны — не «колонна»).
            RoomBoundarySegment dominant = group.Payloads.OrderByDescending(static p => p.Segment.Length).First();

            // Все комнаты группы — для серого цвета merged-линии и для sharedSmall (6.7);
            // комната представителя — первой (стабильный Rooms[0] для цвета).
            IReadOnlyList<Room> rooms =
            [
                .. group.Payloads
                    .Select(static p => p.Room)
                    .GroupBy(static r => r.Id)
                    .Select(static g => g.First())
                    .OrderBy(r => r.Id == dominant.Room.Id ? 0 : 1),
            ];

            // Все элементы группы: фильтр (6.7) выбирает из них самый валидный,
            // чтобы merged-линия не отбрасывалась из-за случайной грани колонны/разделителя.
            IReadOnlyList<ElementId> elementIds = [.. group.Payloads.Select(static p => p.BoundaryElementId).Distinct()];

            merged.Add(new RoomBoundarySegment(dominant.Room, dominant.BoundaryElementId, group.MergedSegment, rooms, elementIds));
        }

        return merged;
    }


    /// <summary>Кэш doc.GetElement по BoundaryElementId; общий для Collect и RoomBoundaryFilter.</summary>
    internal static Element? GetCachedElement(ElementId elementId, Document doc, Dictionary<ElementId, Element?> elementCache)
    {
        if (!elementCache.TryGetValue(elementId, out Element? element))
        {
            element = doc.GetElement(elementId);
            elementCache[elementId] = element;
        }

        return element;
    }


    // Ближайший BoundarySegment к midpoint кривой (допуск ElementMatchToleranceMm).
    private static ElementId ResolveElementId(Curve curve, IReadOnlyList<BoundarySegment> sourceSegments)
    {
        ElementId bestId = ElementId.InvalidElementId;
        XYZ midpoint = curve.Evaluate(0.5, true);
        double bestDistance = double.MaxValue;

        foreach (BoundarySegment segment in sourceSegments)
        {
            Curve segCurve = segment.GetCurve();

            IntersectionResult? projection = segCurve.Project(midpoint);

            if (projection is not null)
            {
                double distance = midpoint.DistanceTo(projection.XYZPoint);

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestId = segment.ElementId;
                }
            }
        }

        return bestDistance <= _elementMatchTolerance ? bestId : ElementId.InvalidElementId;
    }


    // Регистрация полигона комнаты для расчёта внутренней нормали.
    private static void RegisterRoomPolygonFromCurveLoops(Room room, IList<CurveLoop> curveLoops)
    {
        List<List<XYZ>> loops = [.. curveLoops.Select(GeometryHelper.TessellateBoundaryLoop)];

        if (loops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, loops);
        }
    }


    // Тесселляция кривой контура в линейные сегменты.
    private static void AddTessellatedSegments(Room room, ElementId elementId, Curve curve, List<RoomBoundarySegment> segments)
    {
        IList<XYZ> points = curve.Tessellate();

        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            XYZ start = points[idx];
            XYZ end = points[idx + 1];

            if (start.IsAlmostEqualTo(end))
            {
                continue;
            }

            segments.Add(new RoomBoundarySegment(room, elementId, Line.CreateBound(start, end), [room], [elementId]));
        }
    }



}
