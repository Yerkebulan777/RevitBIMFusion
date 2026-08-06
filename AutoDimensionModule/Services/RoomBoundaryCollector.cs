using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 2a–2b (AutoDimension.md §2a–2b): помещения (2a), IFC finish-контур + тесселляция (2b.1–2b.5),
/// merge коллинеарных внутри комнаты (2b.6), отсев длинных линий разделения — только если ВСЕ
/// исходные грани merge-группы это RoomSeparation (2b.7), затем передача в
/// <see cref="RoomBoundaryPostFilter"/> (§2b').
/// </summary>
public static class RoomBoundaryCollector
{
    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly double _elementMatchTolerance = UnitManager.MmToFoot(DimensionThresholds.ElementMatchToleranceMm);

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

    private static readonly double _roomSeparationMaxKeepLength = UnitManager.MmToFoot(DimensionThresholds.RoomSeparationMaxKeepMm);

    /// <summary>Шаг 2a (AutoDimension.md §2a): валидные помещения уровня — размещённые, Area &gt; 0, по убыванию площади.</summary>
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

        // Большие помещения первыми: их границы формируют опорные линии до фильтра малых.
        rooms.Sort(static (left, right) => right.Area.CompareTo(left.Area));

        return rooms;
    }


    /// <summary>Шаг 2b (AutoDimension.md §2b, подшаги 2b.1–2b.8): сбор finish-границ всех помещений, merge и первичная фильтрация.</summary>
    public static List<RoomBoundarySegment> Collect(IEnumerable<Room> rooms, ViewPlan view, ILogger? logger = null)
    {
        var segments = new List<RoomBoundarySegment>(1000);
        int skippedNoBoundary = 0;
        int skippedIfcFailed = 0;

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
                            logger?.LogDebug("Room {RoomName} {RoomNumber}: ElementId не найден для сегмента контура", room.Name, room.Number);
                        }

                        AddTessellatedSegments(room, elementId, curve, segments);
                    }
                }
            }
        }

        int rawCount = segments.Count;

        var elementCache = new Dictionary<ElementId, Element?>();

        List<(RoomBoundarySegment Segment, bool AllPayloadsAreRoomSeparation)> mergedSegments =
            MergeCollinearBoundariesPerRoom(segments, view.Document, elementCache, logger);
        List<RoomBoundarySegment> separationFiltered = FilterLongRoomSeparationLines(mergedSegments, logger);
        RoomBoundaryPostFilter.Result filtered = RoomBoundaryPostFilter.Apply(separationFiltered, view, elementCache, logger);

        logger?.LogInformation(
            "Шаг 2b: сегментов={SegmentCount} (merge {RawCount} → {MergedCount}, разделители>{SeparationMm}мм " +
            "отфильтрованы={SeparationFiltered}; " +
            "short={Short}, hiddenThin={HiddenThin}, sharedSmall={SharedSmall}, keptInsulation={Insulation}), " +
            "без контура={SkippedRooms}, IFC ошибка={SkippedIfc}",
            filtered.Segments.Count,
            rawCount,
            mergedSegments.Count,
            DimensionThresholds.RoomSeparationMaxKeepMm,
            mergedSegments.Count - separationFiltered.Count,
            filtered.FilteredShort,
            filtered.FilteredHiddenThin,
            filtered.FilteredSharedSmall,
            filtered.KeptInsulation,
            skippedNoBoundary,
            skippedIfcFailed);

        return [.. filtered.Segments];
    }


    private static List<(RoomBoundarySegment Segment, bool AllPayloadsAreRoomSeparation)> MergeCollinearBoundariesPerRoom(
        IReadOnlyList<RoomBoundarySegment> segments, Document doc, Dictionary<ElementId, Element?> elementCache, ILogger? logger)
    {
        var merged = new List<(RoomBoundarySegment Segment, bool AllPayloadsAreRoomSeparation)>();

        foreach (IGrouping<ElementId, RoomBoundarySegment> roomGroup in segments.GroupBy(static s => s.Room.Id))
        {
            merged.AddRange(MergeCollinearBoundariesForRoom([.. roomGroup], doc, elementCache, logger));
        }

        return merged;
    }


    // Шаг 2b.6 (AutoDimension.md §2b.6): merge коллинеарных finish-границ одной комнаты.
    private static List<(RoomBoundarySegment Segment, bool AllPayloadsAreRoomSeparation)> MergeCollinearBoundariesForRoom(
        IReadOnlyList<RoomBoundarySegment> segments, Document doc, Dictionary<ElementId, Element?> elementCache, ILogger? logger)
    {
        List<MergedLineGroup<RoomBoundarySegment>> groups = RoomLineMerger.MergeFinishBoundaries(segments, logger);

        var merged = new List<(RoomBoundarySegment Segment, bool AllPayloadsAreRoomSeparation)>(groups.Count);

        foreach (MergedLineGroup<RoomBoundarySegment> group in groups)
        {
            RoomBoundarySegment firstSegment = group.Payloads[0];

            bool allRoomSeparation = group.Payloads.All(payload => IsRoomSeparationElement(payload.BoundaryElementId, doc, elementCache));

            merged.Add((new RoomBoundarySegment(firstSegment.Room, firstSegment.BoundaryElementId, group.MergedSegment), allRoomSeparation));
        }

        return merged;
    }


    private static bool IsRoomSeparationElement(ElementId elementId, Document doc, Dictionary<ElementId, Element?> elementCache) =>
        GetCachedElement(elementId, doc, elementCache)?.Category?.Id == _roomSeparationCategoryId;


    /// <summary>Кэш <c>doc.GetElement</c> по BoundaryElementId — один и тот же элемент граничит с несколькими
    /// сегментами (до и после merge), общий для <see cref="Collect"/> и <see cref="RoomBoundaryPostFilter"/>.</summary>
    internal static Element? GetCachedElement(ElementId elementId, Document doc, Dictionary<ElementId, Element?> elementCache)
    {
        if (!elementCache.TryGetValue(elementId, out Element? element))
        {
            element = doc.GetElement(elementId);
            elementCache[elementId] = element;
        }

        return element;
    }


    /// <summary>
    /// Шаг 2b.7 (AutoDimension.md §2b.7), после merge: линии, у которых <b>все</b> исходные (до 2b.6)
    /// грани принадлежат разделителям помещений (<see cref="BuiltInCategory.OST_RoomSeparationLines"/>),
    /// длиннее <see cref="DimensionThresholds.RoomSeparationMaxKeepMm"/> не учитываются. Линия, где
    /// разделитель смержился с гранью стены, под отсев не попадает — стеновая часть несёт размерную информацию.
    /// </summary>
    private static List<RoomBoundarySegment> FilterLongRoomSeparationLines(
        List<(RoomBoundarySegment Segment, bool AllPayloadsAreRoomSeparation)> segments, ILogger? logger)
    {
        var kept = new List<RoomBoundarySegment>(segments.Count);

        foreach ((RoomBoundarySegment segment, bool allPayloadsAreRoomSeparation) in segments)
        {
            bool isLongSeparationLine = allPayloadsAreRoomSeparation
                && segment.Segment.Length > _roomSeparationMaxKeepLength;

            if (isLongSeparationLine)
            {
                logger?.LogDebug(
                    "Room {RoomNumber} ({RoomId}): разделитель {ElementId} длиной {LengthMm:F0} мм > {MaxMm} мм — отфильтрован",
                    segment.Room.Number,
                    segment.Room.Id,
                    segment.BoundaryElementId,
                    UnitManager.FootToMm(segment.Segment.Length),
                    DimensionThresholds.RoomSeparationMaxKeepMm);

                continue;
            }

            kept.Add(segment);
        }

        return kept;
    }


    // Шаг 2b.4 (AutoDimension.md §2b.4): ближайший BoundarySegment к midpoint кривой (допуск ElementMatchToleranceMm).
    private static ElementId ResolveElementId(Curve curve, IReadOnlyList<BoundarySegment> sourceSegments)
    {
        ElementId bestId = ElementId.InvalidElementId;
        XYZ midpoint = curve.Evaluate(0.5, true);
        double bestDistance = double.MaxValue;

        foreach (BoundarySegment segment in sourceSegments)
        {
            IntersectionResult? projection = segment.GetCurve().Project(midpoint);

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


    // Шаг 2b.3 (AutoDimension.md §2b.3): регистрация полигона комнаты для внутренней нормали (2c.1).
    private static void RegisterRoomPolygonFromCurveLoops(Room room, IList<CurveLoop> curveLoops)
    {
        List<List<XYZ>> loops = [.. curveLoops.Select(GeometryHelper.TessellateBoundaryLoop)];

        if (loops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, loops);
        }
    }


    // Шаг 2b.5 (AutoDimension.md §2b.5): тесселляция кривой контура в линейные сегменты.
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

            segments.Add(new RoomBoundarySegment(room, elementId, Line.CreateBound(start, end)));
        }
    }



}
