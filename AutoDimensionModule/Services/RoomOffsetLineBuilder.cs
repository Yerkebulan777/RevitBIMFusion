using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static partial class RoomOffsetLineBuilder
{
    public static List<DimLine> ApplyOffset(IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        var shifted = new List<DimLine>(lines.Count);
        foreach (DimLine line in lines)
        {
            DimLine measured = line with { WallAxisGapMm = PlanWallAxes.MeasureShiftDepthMm(line, walls, lines) };
            double baseMm = DimensionThresholds.ResolveRoomOffsetMm(measured.ShiftNormal.X, measured.ShiftNormal.Y);
            double gapMm = DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(
                UnitManager.FootSqToMeterSq(measured.Rooms.Max(static room => room.IsoperimetricAreaFtSq)), measured.WallAxisGapMm);
            double shapeMm = measured.Rooms.Max(room => DimensionThresholds.ResolveRoomOffsetShapeCorrectionMm(
                UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq), measured.WallAxisGapMm, room.ShapeComplexity));
            double shortMm = DimensionThresholds.ResolveRoomOffsetShortLineMm(UnitManager.FootToWholeMm(measured.Length));
            shifted.Add(measured with
            {
                PerpOffset = measured.PerpOffset + UnitManager.MmToFoot(baseMm + gapMm + shapeMm + shortMm),
                OffsetWhy = DimLineLogText.FormatOffsetReason(baseMm, gapMm, shapeMm, shortMm),
            });
        }

        return [.. shifted.Select(line => line with { WallAxisGapMm = PlanWallAxes.MeasureShiftDepthMm(line, walls, shifted) })];
    }
}
