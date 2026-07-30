using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Единственный merge finish-границ помещений (до offset).</summary>
public static class RoomLineMerger
{
    private static readonly RoomSideMergeOptions<RoomBoundarySegment> _boundaryRoomSide = new(
        static segment => segment.Room,
        static segment => segment.RoomCentroid,
        PlanDimensionThresholds.RoomInteriorStepMm,
        PlanDimensionThresholds.RoomPolygonProbeMm);


    public static List<MergedLineGroup<RoomBoundarySegment>> MergeFinishBoundaries(
        IReadOnlyList<RoomBoundarySegment> segments,
        ILogger? logger = null)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomBoundarySegment>> mergeable = segments
            .Select(segment =>
            {
                XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
                    segment.Segment,
                    segment.Room,
                    logger,
                    PlanDimensionThresholds.RoomInteriorStepMm,
                    PlanDimensionThresholds.RoomPolygonProbeMm);

                return ParallelLineMerger.CreateSegment(segment.Segment, inwardNormal, segment);
            })
            .ToList();

        List<MergedLineGroup<RoomBoundarySegment>> groups = ParallelLineMerger.MergeTowardRoomSide(
            mergeable,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            _boundaryRoomSide,
            static (left, right) => left.Payload.Room.Id == right.Payload.Room.Id,
            logger);

        if (groups.Count < segments.Count)
        {
            logger?.LogDebug(
                "Merge finish-границ: {RawCount} → {MergedCount} (порог {ThresholdMm} мм)",
                segments.Count,
                groups.Count,
                PlanDimensionThresholds.FinishBoundaryMergeMm);
        }

        // ponytail: диагностический лог — угол направления каждой merged finish-группы к ближайшей оси сетки.
        // Отклонение > 1° от 0°/90° → кандидат в диагональ, срезающую угол (искомый дефект).
        for (int idx = 0; idx < groups.Count; idx++)
        {
            MergedLineGroup<RoomBoundarySegment> group = groups[idx];
            double angleRad = Math.Atan2(Math.Abs(group.Direction.Y), Math.Abs(group.Direction.X));
            double gridDeviationDeg = Math.Min(angleRad, Math.PI / 2 - angleRad) * 180.0 / Math.PI;
            bool nonGrid = gridDeviationDeg > 1.0;

            logger?.LogDebug(
                "Merge finish-группа #{Index}: angle2grid={Deviation:F1}°{Flag}, L={LengthMm:F0} мм, segs={Segs}, room={RoomNumber} ({RoomId})",
                idx,
                gridDeviationDeg,
                nonGrid ? " [НЕ-ОРТОГОНАЛЬНА]" : "",
                UnitManager.FootToMm(group.MergedSegment.Length),
                group.Payloads.Count,
                group.Payloads[0].Room.Number,
                group.Payloads[0].Room.Id);
        }

        return groups;
    }
}
