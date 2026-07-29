using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Смещение finish-линий внутрь помещения — только после единственного merge в <see cref="RoomBoundaryCollector"/>.
/// </summary>
public static class RoomOffsetLineBuilder
{
    private static readonly double _offsetDistance = UnitManager.MmToFoot(PlanDimensionThresholds.RoomOffsetMm);

    public static List<RoomMergedOffsetLine> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var chains = new List<RoomMergedOffsetLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildMergedOffsetLine(boundary, logger, out RoomMergedOffsetLine? chain))
            {
                chains.Add(chain);
            }
        }

        logger?.LogInformation(
            "Шаг 2c: цепочек={Count} (из {BoundaryCount} merge-сегм., смещение {OffsetMm} мм)",
            chains.Count,
            boundaries.Count,
            PlanDimensionThresholds.RoomOffsetMm);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
    }


    /// <summary>Offset-линия для отладки (тот же расчёт, что production).</summary>
    public static Line? TryBuildOffsetLine(RoomBoundarySegment boundary, ILogger? logger = null)
    {
        if (!TryBuildMergedOffsetLine(boundary, logger, out RoomMergedOffsetLine? chain))
        {
            return null;
        }

        XYZ start = (chain.Direction * chain.AlongMin) + (chain.InwardNormal * chain.MergedPerpOffset);
        XYZ end = (chain.Direction * chain.AlongMax) + (chain.InwardNormal * chain.MergedPerpOffset);

        return start.IsAlmostEqualTo(end) ? null : Line.CreateBound(start, end);
    }


    private static bool TryBuildMergedOffsetLine(
        RoomBoundarySegment boundary,
        ILogger? logger,
        out RoomMergedOffsetLine chain)
    {
        chain = null!;

        Line finish = boundary.Segment;
        XYZ start = finish.GetEndPoint(0);
        XYZ end = finish.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return false;
        }

        XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
            finish,
            boundary.Room,
            logger,
            PlanDimensionThresholds.RoomInteriorStepMm,
            PlanDimensionThresholds.RoomPolygonProbeMm);

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = finish.Evaluate(0.5, true);
        double wallPerpCoord = mid.DotProduct(inwardNormal);
        double perpOffset = wallPerpCoord + _offsetDistance;

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        chain = new RoomMergedOffsetLine(
            direction,
            inwardNormal,
            perpOffset,
            alongMin,
            alongMax,
            [new BoundarySegmentRef(boundary.Room, boundary.BoundaryElementId, finish)],
            [boundary.Room]);

        return true;
    }
}
