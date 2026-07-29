using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class RoomBoundaryCollector
{
    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
    };

    public static List<RoomBoundarySegment> Collect(IEnumerable<Room> rooms, ILogger? logger = null)
    {
        var segments = new List<RoomBoundarySegment>();
        int skippedNoBoundary = 0;

        foreach (Room room in rooms)
        {
            IList<IList<BoundarySegment>>? loops = room.GetBoundarySegments(_boundaryOptions);

            if (loops is null || loops.Count == 0)
            {
                skippedNoBoundary++;
                logger?.LogDebug("Room {RoomId}: no boundary segments", room.Id);
                continue;
            }

            XYZ centroid = GeometryHelper.CalculateRoomCentroid(room);

            foreach (IList<BoundarySegment> loop in loops)
            {
                foreach (BoundarySegment boundarySegment in loop)
                {
                    AddTessellatedSegments(room, boundarySegment, centroid, segments);
                }
            }
        }

        logger?.LogInformation("Шаг 2b: сегментов={SegmentCount}, без контура={SkippedRooms}", segments.Count, skippedNoBoundary);

        if (segments.Count == 0 && skippedNoBoundary > 0)
        {
            logger?.LogWarning("Нет границ помещений — проверьте размещение Room");
        }

        return segments;
    }


    private static void AddTessellatedSegments(
        Room room,
        BoundarySegment boundarySegment,
        XYZ centroid,
        List<RoomBoundarySegment> segments)
    {
        Curve curve = boundarySegment.GetCurve();
        ElementId elementId = boundarySegment.ElementId;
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
