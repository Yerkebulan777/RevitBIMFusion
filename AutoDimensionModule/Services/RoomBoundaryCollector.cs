using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

public static class RoomBoundaryCollector
{
    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly double _elementMatchTolerance =
        UnitManager.MmToFoot(PlanDimensionThresholds.ElementMatchToleranceMm);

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

        return rooms;
    }

    public static List<RoomBoundarySegment> Collect(IEnumerable<Room> rooms, ILogger? logger = null)
    {
        var segments = new List<RoomBoundarySegment>();
        int skippedNoBoundary = 0;
        int skippedIfcFailed = 0;

        foreach (Room room in rooms)
        {
            IList<IList<BoundarySegment>>? segmentLoops = room.GetBoundarySegments(_boundaryOptions);

            if (segmentLoops is null || segmentLoops.Count == 0)
            {
                skippedNoBoundary++;
                logger?.LogDebug("Room {RoomId}: no boundary segments", room.Id);
                continue;
            }

            XYZ centroid = GeometryHelper.CalculateRoomCentroid(room);
            BoundarySegment[] sourceSegments = [.. segmentLoops.SelectMany(static loop => loop)];

            IList<CurveLoop> curveLoops;

            try
            {
                curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true);
            }
            catch (InvalidOperationException ex)
            {
                skippedIfcFailed++;
                logger?.LogWarning("Room {RoomId}: GetRoomBoundaryAsCurveLoopArray — {Message}", room.Id, ex.Message);
                continue;
            }

            if (curveLoops.Count == 0)
            {
                skippedIfcFailed++;
                logger?.LogWarning("Room {RoomId}: GetRoomBoundaryAsCurveLoopArray вернул пустой контур", room.Id);
                continue;
            }

            RegisterRoomPolygonFromCurveLoops(room, curveLoops);

            foreach (CurveLoop curveLoop in curveLoops)
            {
                foreach (Curve curve in curveLoop)
                {
                    ElementId elementId = ResolveElementId(curve, sourceSegments);

                    if (elementId == ElementId.InvalidElementId)
                    {
                        logger?.LogDebug("Room {RoomId}: ElementId не найден для сегмента контура", room.Id);
                    }

                    AddTessellatedSegments(room, elementId, curve, centroid, segments);
                }
            }
        }

        int rawCount = segments.Count;
        List<RoomBoundarySegment> mergedSegments = MergeCollinearBoundariesPerRoom(segments, logger);

        logger?.LogInformation(
            "Шаг 2b: сегментов={SegmentCount} (merge {RawCount} → {MergedCount}), без контура={SkippedRooms}, IFC ошибка={SkippedIfc}",
            mergedSegments.Count,
            rawCount,
            mergedSegments.Count,
            skippedNoBoundary,
            skippedIfcFailed);

        if (mergedSegments.Count == 0 && skippedNoBoundary + skippedIfcFailed > 0)
        {
            logger?.LogWarning("Нет границ помещений — проверьте размещение Room");
        }

        return mergedSegments;
    }


    private static List<RoomBoundarySegment> MergeCollinearBoundariesPerRoom(
        IReadOnlyList<RoomBoundarySegment> segments,
        ILogger? logger)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        var merged = new List<RoomBoundarySegment>();

        foreach (IGrouping<ElementId, RoomBoundarySegment> roomGroup in segments.GroupBy(static s => s.Room.Id))
        {
            merged.AddRange(MergeCollinearBoundariesForRoom([.. roomGroup], logger));
        }

        return merged;
    }


    private static List<RoomBoundarySegment> MergeCollinearBoundariesForRoom(
        IReadOnlyList<RoomBoundarySegment> segments,
        ILogger? logger)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        List<MergedLineGroup<RoomBoundarySegment>> groups = RoomLineMerger.MergeFinishBoundaries(segments, logger);

        var merged = new List<RoomBoundarySegment>(groups.Count);

        foreach (MergedLineGroup<RoomBoundarySegment> group in groups)
        {
            RoomBoundarySegment first = group.Payloads[0];
            merged.Add(new RoomBoundarySegment(
                first.Room,
                first.BoundaryElementId,
                group.MergedSegment,
                first.RoomCentroid));
        }

        return merged;
    }


    private static ElementId ResolveElementId(Curve curve, IReadOnlyList<BoundarySegment> sourceSegments)
    {
        ElementId bestId = ElementId.InvalidElementId;
        XYZ midpoint = curve.Evaluate(0.5, true);
        double bestDistance = double.MaxValue;

        foreach (BoundarySegment segment in sourceSegments)
        {
            IntersectionResult? projection = segment.GetCurve().Project(midpoint);
            if (projection is null)
            {
                continue;
            }

            double distance = midpoint.DistanceTo(projection.XYZPoint);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestId = segment.ElementId;
            }
        }

        return bestDistance <= _elementMatchTolerance ? bestId : ElementId.InvalidElementId;
    }


    private static void RegisterRoomPolygonFromCurveLoops(Room room, IList<CurveLoop> curveLoops)
    {
        CurveLoop? outerLoop = null;
        double bestArea = 0;

        foreach (CurveLoop curveLoop in curveLoops)
        {
            List<XYZ> loopPoints = TessellateCurveLoop(curveLoop);
            double area = Math.Abs(ComputeLoopSignedArea(loopPoints));

            if (area > bestArea)
            {
                bestArea = area;
                outerLoop = curveLoop;
            }
        }

        if (outerLoop is null)
        {
            return;
        }

        GeometryHelper.RegisterRoomPolygon(room, TessellateCurveLoop(outerLoop));
    }


    private static List<XYZ> TessellateCurveLoop(CurveLoop curveLoop)
    {
        var points = new List<XYZ>();

        foreach (Curve curve in curveLoop)
        {
            IList<XYZ> tessellated = curve.Tessellate();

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


    private static double ComputeLoopSignedArea(IReadOnlyList<XYZ> points)
    {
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


    private static void AddTessellatedSegments(
        Room room,
        ElementId elementId,
        Curve curve,
        XYZ centroid,
        List<RoomBoundarySegment> segments)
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

            segments.Add(new RoomBoundarySegment(
                room,
                elementId,
                Line.CreateBound(start, end),
                centroid));
        }
    }
}
