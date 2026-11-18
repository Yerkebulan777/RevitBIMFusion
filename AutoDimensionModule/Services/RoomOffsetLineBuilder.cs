using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static partial class RoomOffsetLineBuilder
{
    public static List<DimLine> ApplyOffset(IReadOnlyList<DimLine> lines, DimLineContext context)
    {
        var shifted = new List<DimLine>(lines.Count);
        foreach (DimLine line in lines)
        {
            DimLine measured = context.WithWallAxisGap(line);
            double baseMm = DimensionThresholds.ResolveRoomOffsetMm(measured.ShiftNormal.X, measured.ShiftNormal.Y);
            double gapMm = DimensionThresholds.ResolveRoomOffsetExtraMm(
                measured.Weight, UnitManager.FootToWholeMm(measured.Length),
                UnitManager.FootSqToMeterSq(measured.Rooms.Max(static room => room.IsoperimetricAreaFtSq)), measured.WallAxisGapMm);
            double shortMm = DimensionThresholds.ResolveRoomOffsetShortLineMm(UnitManager.FootToWholeMm(measured.Length));
            shifted.Add(measured with
            {
                PerpOffset = measured.PerpOffset + UnitManager.MmToFoot(baseMm + gapMm + shortMm),
                OffsetWhy = DimLineLogText.FormatOffsetReason(baseMm, gapMm, shortMm),
            });
        }

        return [.. shifted.Select(context.WithWallAxisGap)];
    }
}
