using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomDimensionService
{
    public static int DrawStageLines(
        Document doc,
        View view,
        RoomCollectResult stages,
        IReadOnlyList<RoomLine> finalLines,
        DebugWorksets styles,
        ILogger? logger = null)
    {
        int finishDrawn = DrawDebugLines(
            doc, view, stages.Finish, color: null, 2, styles.Finish, logger);
        int mergeDrawn = DrawDebugLines(
            doc, view, stages.Merged, DebugWorksets.MergeColor, 4, styles.Merge, logger);
        int offsetDrawn = DrawDebugLines(
            doc, view, stages.Offset, DebugWorksets.OffsetColor, 4, styles.Offset, logger);
        int beforeCullDrawn = DrawDebugLines(
            doc, view, stages.BeforeCull, DebugWorksets.BeforeCullColor, 5, styles.BeforeCull, logger);
        int afterCullDrawn = DrawDebugLines(
            doc, view, stages.AfterCull, DebugWorksets.AfterCullColor, 5, styles.AfterCull, logger);
        int finalDrawn = DrawDebugLines(
            doc, view, finalLines, DebugWorksets.FinalColor, PlanDebugLineHelper.DefaultWeight, styles.Final, logger);

        logger?.LogDebug(
            "room-стадии: finish {Finish}, merge {Merge}, offset {Offset}, до отсева {BeforeCull}, после отсева {AfterCull}, итог {Final}",
            finishDrawn,
            mergeDrawn,
            offsetDrawn,
            beforeCullDrawn,
            afterCullDrawn,
            finalDrawn);

        if (finalDrawn == 0 && finalLines.Count > 0)
        {
            logger?.LogWarning("room-линии: все отклонены DetailLine API");
        }

        return finalDrawn;
    }

    private static int DrawDebugLines(
        Document doc,
        View view,
        IReadOnlyList<RoomLine> lines,
        Color? color,
        int weight,
        ElementId lineStyleId,
        ILogger? logger)
    {
        int drawn = 0;

        foreach (RoomLine line in lines)
        {
            if (!TryBuildDimensionLine(view, line, out Line dimLine))
            {
                continue;
            }

            Color lineColor = color ?? DebugWorksets.FinishColorForWeight(line.Weight);

            if (PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    dimLine,
                    lineColor,
                    weight,
                    logger,
                    out _,
                    "room-линии: комната",
                    lineStyleId: lineStyleId))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static bool TryBuildDimensionLine(View view, RoomLine line, out Line dimLine)
    {
        dimLine = null!;

        double span = line.AlongMax - line.AlongMin;

        if (span < 1e-9)
        {
            return false;
        }

        // Продольные пределы финальные: merge сначала выполняется внутри Room.Id,
        // затем между помещениями без отсева между стадиями.
        dimLine = CanonicalLineBuilder.Build(
            TopologyXyz.ToXyz(line.Direction),
            TopologyXyz.ToXyz(line.Perpendicular),
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            view.Origin.Z);
        return true;
    }
}
