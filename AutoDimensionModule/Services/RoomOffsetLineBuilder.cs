using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class RoomOffsetLineBuilder
{
    private static readonly double _offsetDistance = UnitManager.MmToFoot(PlanDimensionThresholds.RoomOffsetMm);

    public static List<RoomOffsetLineCandidate> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var candidates = new List<RoomOffsetLineCandidate>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildCandidate(boundary, logger, out RoomOffsetLineCandidate? candidate))
            {
                candidates.Add(candidate);
            }
        }

        logger?.LogInformation("Шаг 2c: кандидатов={Count} (из {BoundaryCount} сегм.)", candidates.Count, boundaries.Count);

        if (candidates.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Кандидаты линий не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return candidates;
    }


    private static bool TryBuildCandidate(RoomBoundarySegment boundary, ILogger? logger, out RoomOffsetLineCandidate candidate)
    {
        candidate = null!;

        Line segment = boundary.Segment;
        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return false;
        }

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = segment.Evaluate(0.5, true);

        // Внутрь определяем топологически (IsPointInRoom), а не по центроиду:
        // для Г/П-образных помещений центроид лежит вне контура или не на той стороне сегмента.
        XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
            segment,
            boundary.Room,
            boundary.RoomCentroid,
            logger,
            PlanDimensionThresholds.RoomInteriorStepMm,
            PlanDimensionThresholds.RoomSideProbeMm);

        double wallPerpCoord = mid.DotProduct(inwardNormal);
        double perpOffset = wallPerpCoord + _offsetDistance;

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        candidate = new RoomOffsetLineCandidate(
            boundary.Room,
            direction,
            inwardNormal,
            perpOffset,
            wallPerpCoord,
            alongMin,
            alongMax,
            new BoundarySegmentRef(boundary.Room, boundary.BoundaryElementId, segment));

        return true;
    }
}
