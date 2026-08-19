using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomDimensionService
{
    public static int DrawStageLines(
        View view,
        RoomCollectResult stages,
        IReadOnlyList<RoomLine> finalLines,
        DebugWorksets styles,
        DimLog log)
    {
        // Команда создаёт диагностические линии: прошлое скрытие подкатегории не должно
        // маскировать снимки 03/04, уже созданные в этой транзакции.
        CategoryNameMap lineSubcategories = view.Document.Settings.Categories
            .get_Item(BuiltInCategory.OST_Lines)
            .SubCategories;
        view.SetCategoryHidden(lineSubcategories.get_Item(DebugWorksets.MergeName).Id, false);
        view.SetCategoryHidden(lineSubcategories.get_Item(DebugWorksets.OffsetName).Id, false);

        int finishDrawn = DrawDebugLines(
            view, stages.Finish, color: null, 2, styles.Finish, log);
        int mergeDrawn = DrawDebugLines(
            view, stages.LocalMerged, DebugWorksets.MergeColor, 4, styles.Merge, log);
        int offsetDrawn = DrawDebugLines(
            view, stages.Offset, DebugWorksets.OffsetColor, 4, styles.Offset, log);
        int invisibleDrawn = DrawDebugLines(
            view, stages.AfterInvisible, DebugWorksets.InvisibleColor, 5, styles.Invisible, log);
        int crossMergeDrawn = DrawDebugLines(
            view, stages.CrossMerged, DebugWorksets.CrossMergeColor, 5, styles.CrossMerge, log);
        int cullDrawn = DrawDebugLines(
            view, stages.Culled, DebugWorksets.CullColor, 5, styles.Cull, log);
        int finalDrawn = DrawDebugLines(
            view, finalLines, DebugWorksets.FinalColor, PlanDebugLineHelper.DefaultWeight, styles.Final, log);

        log.Dbg(
            "room-stages: finish {Finish}, merge {Merge}, offset {Offset}, invisible {Invisible}, cross-merge {CrossMerge}, culled {Cull}, final {Final}",
            finishDrawn,
            mergeDrawn,
            offsetDrawn,
            invisibleDrawn,
            crossMergeDrawn,
            cullDrawn,
            finalDrawn);

        if (finalDrawn == 0 && finalLines.Count > 0)
        {
            log.Warn("room-lines: all rejected by DetailLine API");
        }

        return finalDrawn;
    }

    private static int DrawDebugLines(
        View view,
        IReadOnlyList<RoomLine> lines,
        Color? color,
        int weight,
        ElementId lineStyleId,
        DimLog log)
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
                    view.Document,
                    view,
                    dimLine,
                    lineColor,
                    weight,
                    log.Logger,
                    out _,
                    "room-lines: room",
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

        // Продольные пределы финальные: локальный merge (03), затем общий merge всех линий (06).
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
