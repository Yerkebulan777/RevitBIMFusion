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
/// Шаг 2a–2b: сбор помещений, IFC finish-контур, merge, затем <see cref="RoomBoundaryPostFilter"/>.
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

        List<RoomBoundarySegment> mergedSegments = MergeCollinearBoundariesPerRoom(segments, logger);
        List<RoomBoundarySegment> separationFiltered = FilterLongRoomSeparationLines(mergedSegments, view.Document, logger);
        RoomBoundaryPostFilter.Result filtered = RoomBoundaryPostFilter.Apply(separationFiltered, view, logger);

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


    private static List<RoomBoundarySegment> MergeCollinearBoundariesPerRoom(IReadOnlyList<RoomBoundarySegment> segments, ILogger? logger)
    {
        var merged = new List<RoomBoundarySegment>();

        foreach (IGrouping<ElementId, RoomBoundarySegment> roomGroup in segments.GroupBy(static s => s.Room.Id))
        {
            merged.AddRange(MergeCollinearBoundariesForRoom([.. roomGroup], logger));
        }

        return merged;
    }


    private static List<RoomBoundarySegment> MergeCollinearBoundariesForRoom(IReadOnlyList<RoomBoundarySegment> segments, ILogger? logger)
    {
        List<MergedLineGroup<RoomBoundarySegment>> groups = RoomLineMerger.MergeFinishBoundaries(segments, logger);

        var merged = new List<RoomBoundarySegment>(groups.Count);

        foreach (MergedLineGroup<RoomBoundarySegment> group in groups)
        {
            RoomBoundarySegment firstSegment = group.Payloads[0];
            merged.Add(new RoomBoundarySegment(firstSegment.Room, firstSegment.BoundaryElementId, group.MergedSegment));
        }

        return merged;
    }


    /// <summary>
    /// После merge: линии по грани стен-разделителей помещений длиннее
    /// <see cref="DimensionThresholds.RoomSeparationMaxKeepMm"/> не учитываются.
    /// </summary>
    private static List<RoomBoundarySegment> FilterLongRoomSeparationLines(List<RoomBoundarySegment> segments, Document doc, ILogger? logger)
    {
        var kept = new List<RoomBoundarySegment>(segments.Count);

        foreach (RoomBoundarySegment segment in segments)
        {
            bool isLongSeparationLine = segment.Segment.Length > _roomSeparationMaxKeepLength
                && doc.GetElement(segment.BoundaryElementId)?.Category?.Id == _roomSeparationCategoryId;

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


    private static void RegisterRoomPolygonFromCurveLoops(Room room, IList<CurveLoop> curveLoops)
    {
        List<List<XYZ>> loops = [.. curveLoops.Select(GeometryHelper.TessellateBoundaryLoop)];

        if (loops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, loops);
        }
    }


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
