using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;
        var log = new DimLog(logger);

        log.Logger?.LogInformation("=== AutoDimension: view {ViewId} ({Level}) ===", view.Id, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected);

        if (perimeterFindResult.SelectedCount == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        RoomCollectResult stages = CollectRooms(view, collected, log);

        int perimeterDrawn = 0;
        int roomDrawn = 0;

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension debug lines", () =>
            {
                // До отрисовки: иначе линии прошлого запуска остаются под новыми (backlog P2).
                _ = PlanDebugLineHelper.RemovePreviousDebugLines(
                    doc, view, log.Logger, [.. DebugWorksets.StyleNames, .. DebugWorksets.PreviousStyleNames]);
                PlanDebugLineHelper.TryDeleteNonBuiltInLineStyles(doc, log.Logger);
                var styles = DebugWorksets.Ensure(doc);

                perimeterDrawn = DrawPerimeterLines(view, perimeterFindResult, styles.Perimeter);
                roomDrawn = DrawRoomLines(view, stages, styles, log);
            },
            log.Logger))
        {
            log.Logger?.LogInformation(
                "== Result: perimeter {Perimeter}, rooms {Room} ==",
                perimeterDrawn,
                roomDrawn);
        }

        GeometryHelper.LogRoomSideNormalSummary(log.Logger);

        return DimensionResult.Success();
    }

    // Периметр: контур (шаг 3) → offset наружу → отрисовка валидных сторон (чёрный) и висящих
    // осей (красный) стилем `01 DIM Perim`.
    private static int DrawPerimeterLines(View view, PerimeterFindResult perimeter, ElementId lineStyleId)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view);

        PerimeterContourOffset.Result offset = PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid);
        int drawnValid = DrawLines(view, offset.Lines, DebugWorksets.PerimeterColor, "perimeter contour", lineStyleId);
        int drawnHang = DrawLines(view, result.HangLines, DebugWorksets.PerimeterHangColor, "perimeter contour: hanging", lineStyleId);

        return drawnValid + drawnHang;
    }

    // Тот же паттерн, что DrawRoomLines: PlanDebugLineHelper.TryDraw сам обрабатывает отказы API,
    // отдельная SubTransaction на линию не нужна.
    private static int DrawLines(
        View view, IReadOnlyList<Line> lines, Color color, string context, ElementId lineStyleId)
    {
        int drawn = 0;

        foreach (Line line in lines)
        {
            if (PlanDebugLineHelper.TryDraw(
                    view.Document,
                    view,
                    line,
                    color,
                    PlanDebugLineHelper.DefaultWeight,
                    null,
                    out _,
                    context,
                    lineStyleId: lineStyleId))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static int DrawRoomLines(
        View view,
        RoomCollectResult stages,
        DebugWorksets styles,
        DimLog log)
    {
        // Финал — выход стадии 7 (`07 DIM Final`): после фильтра геометрия не меняется.
        IReadOnlyList<RoomLine> finalLines = stages.Culled;
        int finishDrawn = DrawDebugLines(view, stages.Finish, color: null, 2, styles.Finish, log);
        int mergeDrawn = DrawDebugLines(view, stages.LocalMerged, DebugWorksets.MergeColor, 4, styles.Merge, log);
        int offsetDrawn = DrawDebugLines(view, stages.Offset, DebugWorksets.OffsetColor, 4, styles.Offset, log);
        int extendDrawn = DrawDebugLines(view, stages.Extended, DebugWorksets.ExtendColor, 5, styles.Extend, log);
        int crossMergeDrawn = DrawDebugLines(view, stages.CrossMerged, DebugWorksets.CrossMergeColor, 5, styles.CrossMerge, log);
        int finalDrawn = DrawDebugLines(view, finalLines, DebugWorksets.FinalColor, PlanDebugLineHelper.DefaultWeight, styles.Final, log);
        int normalDrawn = DrawNormalIndicators(view, finalLines, styles.Normal, log);

        log.Logger?.LogDebug(
            "room-stages: finish {Finish}, merge {Merge}, offset {Offset}, extend {Extend}, cross-merge {CrossMerge}, final {Final}",
            finishDrawn,
            mergeDrawn,
            offsetDrawn,
            extendDrawn,
            crossMergeDrawn,
            finalDrawn);

        if (normalDrawn > 0)
        {
            log.Logger?.LogDebug("room-normals: {Drawn}", normalDrawn);
        }

        if (finalDrawn == 0 && finalLines.Count > 0)
        {
            log.Logger?.LogWarning("room-lines: all rejected by DetailLine API");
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

    // Длина красного штриха нормали у середины финальной линии.
    private const double NormalIndicatorLengthMm = 50.0;

    // Штрих нормали у каждой финальной линии: от середины в сторону границы помещения, т.е. против
    // Perpendicular (нормаль — внутрь комнаты, offset шага 4 шёл вдоль неё). Правильный знак — штрих
    // от offset-линии к finish-границе; инвертированный hint (WRN RoomSide fail) сразу виден: штрих
    // уходит вглубь комнаты, а сама линия выпадает из merge (06, оси/нормали ≤ 0.5°) и nested-фильтра
    // (07, встречность) — пара параллельных рядом остаётся несмерженной.
    private static int DrawNormalIndicators(View view, IReadOnlyList<RoomLine> lines, ElementId lineStyleId, DimLog log)
    {
        int drawn = 0;

        foreach (RoomLine line in lines)
        {
            XYZ direction = TopologyXyz.ToXyz(line.Direction);
            XYZ perpendicular = TopologyXyz.ToXyz(line.Perpendicular);
            XYZ mid = (direction * ((line.AlongMin + line.AlongMax) / 2)) + (perpendicular * line.PerpOffset);
            XYZ end = mid - (perpendicular * UnitManager.MmToFoot(NormalIndicatorLengthMm));
            var indicator = Line.CreateBound(
                new XYZ(mid.X, mid.Y, view.Origin.Z),
                new XYZ(end.X, end.Y, view.Origin.Z));

            if (PlanDebugLineHelper.TryDraw(
                    view.Document,
                    view,
                    indicator,
                    DebugWorksets.NormalColor,
                    PlanDebugLineHelper.DefaultWeight,
                    log.Logger,
                    out _,
                    "room-lines: normal",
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

        // Продольные пределы финальные: локальный merge (03), дотяг до стен (05), общий merge (06).
        dimLine = CanonicalLineBuilder.Build(
            TopologyXyz.ToXyz(line.Direction),
            TopologyXyz.ToXyz(line.Perpendicular),
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            view.Origin.Z);
        return true;
    }

    // Группа: Commit RB (авто-regen помещений) → сбор IFC в памяти → RollBack группы.
    // Явный Document.Regenerate не нужен. Отрисовка — отдельная TX.
    private static RoomCollectResult CollectRooms(
        ViewPlan view, IList<Element> collected, DimLog log)
    {
        Document doc = view.Document;
        using TransactionGroup group = new(doc, "Temp room bounding");
        bool grouped = group.Start() == TransactionStatus.Started;
        if (!grouped)
        {
            log.Logger?.LogWarning("RB transaction group failed to start; collecting with current Room Bounding");
        }

        try
        {
            if (grouped)
            {
                _ = TransactionHelper.CreateTransaction(
                    doc, "Temp room bounding", () => RoomBoundingFilter.Apply(collected, view, log), log.Logger);
            }

            return CollectRoomBoundaries(view, log);
        }
        finally
        {
            if (grouped && !group.HasEnded())
            {
                _ = group.RollBack();
            }
        }
    }

    // Стадии 2-4 — в CollectBoundaryLines. Далее по порядку: 5 (дотяг до стен + единственный
    // отсев по длине/весу — Invisible отсеивается всегда, до merge) → 6 (общий merge) →
    // 7 (hole-пары + shared/вложенные — финал).
    private static RoomCollectResult CollectRoomBoundaries(ViewPlan view, DimLog log)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        RoomEarlyStages early = RoomBoundaryCollector.CollectBoundaryLines(rooms, view, log);
        log.Flush(early.Finish.Count, early.LocalMerged.Count);

        List<RoomLine> extended = RoomLineWallExtender.Extend(early.Offset, view, log);
        List<RoomLine> crossMerged = RoomLineMerger.Merge(extended);
        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, view, log);
        List<RoomLine> culled = RoomBoundaryFilter.Apply(holeResolved, log);

        return new RoomCollectResult(
            early.Finish, early.LocalMerged, early.Offset, extended, crossMerged, culled);
    }
}
