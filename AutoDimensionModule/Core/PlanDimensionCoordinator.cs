using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Ui;
using CommonUtils.Helpers;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    private const double DefaultDimensionTextClearanceFt = 0.005;

    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public DimensionResult Execute(UIDocument uidoc, ViewPlan view)
    {
        Document doc = view.Document;

        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);
        if (dimensionTypes.Count == 0)
        {
            return DimensionResult.Failure("Не удалось найти ни одного типа для линейных размеров.");
        }

        PlanDimensionSettings settings = PlanDimensionSettingsStore.Load(logger);
        var dialog = new PlanDimensionDialog(dimensionTypes, settings, logger);
        if (dialog.ShowDialog() != true || dialog.Options is null)
        {
            return DimensionResult.Cancelled();
        }

        PlanDimensionOptions options = dialog.Options;
        PlanDimensionSettingsStore.Save(PlanDimensionSettings.FromOptions(options), logger);
        Dictionary<ElementId, DimensionTextShiftSizing> textShiftSizings = CreateTextShiftSizings(
            options.HorizontalDimensionType,
            options.VerticalDimensionType,
            view.Scale);
        var textWidthMeasurer = new DimensionTextWidthMeasurer(
            doc,
            view,
            [
                new DimensionTextWidthStyle(
                    options.HorizontalDimensionType,
                    textShiftSizings[options.HorizontalDimensionType.Id]),
                new DimensionTextWidthStyle(
                    options.VerticalDimensionType,
                    textShiftSizings[options.VerticalDimensionType.Id]),
            ],
            logger);

        var log = new DimLog(logger);

        log.Logger?.LogInformation("=== AutoDimension: view {ViewId} ({Level}) ===", view.Id, view.GenLevel?.Name);
        log.Logger?.LogInformation(
            "dimensions: horizontal {Horizontal}, vertical {Vertical}",
            options.HorizontalDimensionType.Name,
            options.VerticalDimensionType.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected);

        if (perimeterFindResult.SelectedCount == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        PlanHostSnapshot hosts = PlanHostSnapshot.Collect(view);
        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines =
            BuildPerimeterOffsetLines(view, perimeterFindResult, hosts);
        RoomCollection roomCollection = CollectRooms(view, collected, log, hosts);
        List<RoomLine> roomLines = roomCollection.Lines;
        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension", () =>
            {
                _ = PlanDebugLineHelper.RemovePreviousDebugLines(
                    doc, view, log.Logger, [.. DebugWorksets.StyleNames, .. DebugWorksets.PreviousStyleNames]);
                // Стили 01/07 не удаляем: Revit не переживает Delete+NewSubcategory того же имени
                // в одной TX — подкатегории пропадают, хотя DetailLine уже нарисованы.
                DrawFinalDebugLines(view, perimeterLines, roomLines, log.Logger);

                // Размещение цепочек: периметр → внутренние горизонтальные → внутренние вертикальные;
                // внутри группы — по длине (длинные первыми). Порядок считается чистым планировщиком
                // DimensionPlacer.Plan; создание размеров — через DimensionCreator, раскладка текста — DimensionTextLayoutSession.
                TextOutlineSizing outlineSizing = textWidthMeasurer.MeasureReferenceOutline();
                List<TextOutline> lockedOutlines = ExistingLinearDimensionCleaner.Apply(view, outlineSizing);
                DrawTextOutlineDebugLines(view, lockedOutlines, log.Logger);
                var layout = new DimensionTextLayoutSession(outlineSizing, roomCollection.HostSnapshot, lockedOutlines, log.Logger);
                var creator = new DimensionCreator(view, layout, log.Logger);
                var perimeterPlacements = new List<DimensionPlacementLine>(perimeterLines.Count);
                var roomPlacements = new List<DimensionPlacementLine>(roomLines.Count);
                var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

                int index = 0;
                foreach (PerimeterContour.ContourLine contourLine in perimeterLines)
                {
                    XYZ direction = contourLine.Geometry.Direction;
                    DimensionType dimensionType = options.ForDirection(direction);
                    perimeterPlacements.Add(new DimensionPlacementLine(
                        TopologyXyz.ToTopologyPoint(direction),
                        contourLine.Geometry.Length,
                        index));
                    requests.Add(new DimensionPlacementRequest(
                        contourLine.Geometry,
                        contourLine.DimensionElementIds,
                        dimensionType,
                        new DimensionTextLayoutContext(
                            contourLine.Geometry.Direction,
                            contourLine.OutwardNormal,
                            DimensionTextChainKind.Perimeter)));
                    index++;
                }

                foreach (RoomLine roomLine in roomLines)
                {
                    if (!TryBuildDimensionLine(view, roomLine, out Line dimLine))
                    {
                        continue;
                    }

                    XYZ direction = dimLine.Direction;
                    DimensionType dimensionType = options.ForDirection(direction);
                    roomPlacements.Add(new DimensionPlacementLine(
                        TopologyXyz.ToTopologyPoint(direction),
                        roomLine.AlongMax - roomLine.AlongMin,
                        index));
                    requests.Add(new DimensionPlacementRequest(
                        dimLine,
                        roomLine.DimensionElementIds,
                        dimensionType,
                        new DimensionTextLayoutContext(
                            dimLine.Direction,
                            TopologyXyz.ToXyz(roomLine.Perpendicular),
                            DimensionTextChainKind.Room)));
                    index++;
                }

                foreach (DimensionPlacementLine placement in DimensionPlacer.Plan(perimeterPlacements, roomPlacements))
                {
                    DimensionPlacementRequest request = requests[placement.SourceIndex];
                    creator.Place(request.Line, request.Ids, request.Type, request.Layout);
                }
            },
            log.Logger))
        {
            uidoc.Selection.SetElementIds(perimeterElementIds);
            log.Logger?.LogInformation(
                "== Result: perimeter {Perimeter}, rooms {Room} ==",
                perimeterLines.Count,
                roomLines.Count);
        }

        GeometryHelper.ClearRoomPolygonCache();

        return DimensionResult.Success();
    }

    // Id вдоль offset-сторон контура: BoundId ∪ сырые оси стен/колонн. Разделители
    // помещений сюда не входят. Нулевые и уже удалённые пропускаем — SetElementIds падает.
    private static List<ElementId> CollectPerimeterElementIds(
        Document doc, IReadOnlyList<PerimeterContour.ContourLine> lines)
    {
        var ids = new HashSet<ElementId>();
        foreach (PerimeterContour.ContourLine line in lines)
        {
            foreach (long rawId in line.DimensionElementIds)
            {
                if (rawId == 0)
                {
                    continue;
                }

                ElementId id = TopologyXyz.CreateElementId(rawId);
                if (doc.GetElement(id) is not null)
                {
                    _ = ids.Add(id);
                }
            }
        }

        return [.. ids];
    }

    // Итог на виде: offset-периметр (01) и финал помещений (07), вес 1. Стадии 02/03/06 и hang не рисуем.
    private static void DrawFinalDebugLines(
        View view,
        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines,
        List<RoomLine> roomLines,
        ILogger? logger)
    {
        Document doc = view.Document;
        ElementId perimeterStyle = PlanDebugLineHelper.EnsureLineStyle(
            doc, DebugWorksets.PerimeterName, DebugWorksets.PerimeterColor);
        ElementId finalStyle = PlanDebugLineHelper.EnsureLineStyle(
            doc, DebugWorksets.FinalName, DebugWorksets.FinalColor);

        DrawContourDebugLines(view, perimeterLines, DebugWorksets.PerimeterColor, perimeterStyle, logger);
        DrawRoomDebugLines(view, roomLines, finalStyle, logger);
    }

    private static void DrawContourDebugLines(
        View view,
        IReadOnlyList<PerimeterContour.ContourLine> lines,
        Color color,
        ElementId lineStyleId,
        ILogger? logger)
    {
        foreach (PerimeterContour.ContourLine contourLine in lines)
        {
            _ = PlanDebugLineHelper.TryDraw(
                view.Document,
                view,
                contourLine.Geometry,
                color,
                PlanDebugLineHelper.ThinWeight,
                logger,
                out _,
                "perimeter contour",
                lineStyleId: lineStyleId);
        }
    }

    private static void DrawTextOutlineDebugLines(View view, IReadOnlyList<TextOutline> outlines, ILogger? logger)
    {
        Document doc = view.Document;
        ElementId styleId = PlanDebugLineHelper.EnsureLineStyle(
            doc, DebugWorksets.TextOutlineName, DebugWorksets.TextOutlineColor);
        double minLength = doc.Application.ShortCurveTolerance;
        foreach (TextOutline outline in outlines)
        {
            IReadOnlyList<TopologyPoint> corners = outline.Corners();
            for (int i = 0; i < corners.Count; i++)
            {
                XYZ a = TopologyXyz.ToXyz(corners[i]);
                XYZ b = TopologyXyz.ToXyz(corners[(i + 1) % corners.Count]);
                if (a.DistanceTo(b) < minLength)
                {
                    continue;
                }

                _ = PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    Line.CreateBound(a, b),
                    DebugWorksets.TextOutlineColor,
                    PlanDebugLineHelper.ThinWeight,
                    logger,
                    out _,
                    "text outline",
                    lineStyleId: styleId);
            }
        }
    }

    private static void DrawRoomDebugLines(
        View view, List<RoomLine> lines, ElementId lineStyleId, ILogger? logger)
    {
        foreach (RoomLine roomLine in lines)
        {
            if (!TryBuildDimensionLine(view, roomLine, out Line dimLine))
            {
                continue;
            }

            _ = PlanDebugLineHelper.TryDraw(
                view.Document,
                view,
                dimLine,
                DebugWorksets.FinalColor,
                PlanDebugLineHelper.ThinWeight,
                logger,
                out _,
                "room-lines: room",
                lineStyleId: lineStyleId);
        }
    }

    // Периметр: контур (шаг 3) → offset наружу. Hang не образмериваются и не рисуются.
    private static IReadOnlyList<PerimeterContour.ContourLine> BuildPerimeterOffsetLines(
        View view, PerimeterFindResult perimeter, PlanHostSnapshot hosts)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view,
            hosts);
        return PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid).Lines;
    }

    // Построение размерной линии комнаты: продольные пределы (локальный merge 02, дотяг 03, общий merge 06).
    private static bool TryBuildDimensionLine(View view, RoomLine line, out Line dimLine)
    {
        dimLine = null!;

        double span = line.AlongMax - line.AlongMin;

        if (span < 1e-9)
        {
            return false;
        }

        // Продольные пределы финальные: локальный merge (02), дотяг до стен (03), общий merge (06).
        dimLine = CanonicalLineBuilder.Build(
            TopologyXyz.ToXyz(line.Direction),
            TopologyXyz.ToXyz(line.Perpendicular),
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            view.Origin.Z);
        return true;
    }

    private sealed record RoomCollection(List<RoomLine> Lines, PlanHostSnapshot HostSnapshot);

    // TX: RB on у видимых ≥ 100 мм (и утеплителя) остаётся в модели. Commit даёт авто-regen
    // помещений. Явный Document.Regenerate не нужен. Размеры — отдельная TX.
    private static RoomCollection CollectRooms(
        ViewPlan view, IList<Element> collected, DimLog log, PlanHostSnapshot hosts)
    {
        _ = TransactionHelper.CreateTransaction(
            view.Document,
            "Room Bounding",
            () => RoomBoundingFilter.Apply(collected, view),
            log.Logger);
        return new RoomCollection(CollectRoomBoundaries(view, log, hosts), hosts);
    }

    // Один проход 2–7: 02 CollectBoundaryLines (finish + local merge) → 03 offset + дотяг →
    // 06 merge → 07 hole-пары + shared/вложенные + длина/вес + уникальные Id (финал).
    private static List<RoomLine> CollectRoomBoundaries(ViewPlan view, DimLog log, PlanHostSnapshot hosts)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<RoomLine> localMerged = RoomBoundaryCollector.CollectBoundaryLines(rooms, view, hosts, log);
        log.Flush();

        List<RoomLine> offset = RoomOffsetLineBuilder.ApplyOffset(localMerged);
        List<RoomLine> extended = RoomLineWallExtender.Extend(offset, view);
        List<RoomLine> crossMerged = RoomLineMerger.Merge(extended);
        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, view);
        List<RoomLine> culled = RoomBoundaryFilter.Apply(holeResolved, log);
        return RoomLineDimensionIdCollector.Attach(culled, hosts);
    }

    private static List<DimensionType> CollectLinearDimensionTypes(Document doc)
        => DimensionHelper.GetLinearDimensionTypes(doc)
            .Where(type => type.Name != "Стиль линейных размеров")
            .OrderBy(type => type.Name, NaturalStringComparer.Instance)
            .ToList();

    private static Dictionary<ElementId, DimensionTextShiftSizing> CreateTextShiftSizings(DimensionType horizontalDimensionType, DimensionType verticalDimensionType, int viewScale)
    {
        var result = new Dictionary<ElementId, DimensionTextShiftSizing>();
        foreach (DimensionType dimensionType in new[] { horizontalDimensionType, verticalDimensionType })
        {
            if (!result.ContainsKey(dimensionType.Id))
            {
                Parameter? textSize = dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE);
                Parameter? clearance = dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
                result.Add(
                    dimensionType.Id,
                    DimensionTextShiftSizing.FromTextProperties(
                        textSize?.AsDouble() ?? 0,
                        clearance?.AsDouble() ?? DefaultDimensionTextClearanceFt,
                        viewScale));
            }
        }

        return result;
    }
}
