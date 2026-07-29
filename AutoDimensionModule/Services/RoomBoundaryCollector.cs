using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

public static class RoomBoundaryCollector
{
    private const double BoundaryMergeThresholdMm = 50.0;
    private const double ElementMatchToleranceMm = 200.0;

    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly double _elementMatchTolerance = UnitManager.MmToFoot(ElementMatchToleranceMm);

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
        List<RoomBoundarySegment> mergedSegments = MergeCollinearBoundaries(segments, logger);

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


    private static List<RoomBoundarySegment> MergeCollinearBoundaries(
        IReadOnlyList<RoomBoundarySegment> segments,
        ILogger? logger)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomBoundarySegment>> mergeable = segments
            .Select(segment =>
            {
                XYZ mid = segment.Segment.Evaluate(0.5, true);
                XYZ perpendicularHint = segment.RoomCentroid - mid;
                return ParallelLineMerger.CreateSegment(segment.Segment, perpendicularHint, segment);
            })
            .ToList();

        List<MergedLineGroup<RoomBoundarySegment>> groups = ParallelLineMerger.Merge(
            mergeable,
            BoundaryMergeThresholdMm,
            BoundaryMergeThresholdMm,
            MergedLinePosition.MaxSide,
            (left, right) => left.Payload.Room.Id == right.Payload.Room.Id);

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

        if (merged.Count < segments.Count)
        {
            logger?.LogDebug(
                "Merge границ помещений: {RawCount} → {MergedCount} (порог {ThresholdMm} мм)",
                segments.Count,
                merged.Count,
                BoundaryMergeThresholdMm);
        }

        return merged;
    }


    private static ElementId ResolveElementId(Curve curve, IReadOnlyList<BoundarySegment> sourceSegments)
    {
        XYZ midpoint = curve.Evaluate(0.5, true);
        ElementId bestId = ElementId.InvalidElementId;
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

            if (start.DistanceTo(end) < 1e-9)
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
