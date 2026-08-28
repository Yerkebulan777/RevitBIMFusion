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
        double cutZ = PlanSectionOutline.Elevation(view);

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
        // Round-trip: мутируем загруженную секцию TextLayout именами типов из диалога,
        // иначе новый объект затирает XML-секцию дефолтами (D6).
        settings.HorizontalDimensionTypeName = options.HorizontalDimensionType.Name;
        settings.VerticalDimensionTypeName = options.VerticalDimensionType.Name;
        PlanDimensionSettingsStore.Save(settings, logger);
        DimensionTextLayoutOptions textLayoutOptions = DimensionTextLayoutOptions.Create(settings.TextLayout, logger);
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

        (IReadOnlyList<ElementId> perimeterElementIdList, IReadOnlyList<WallContourSourceSegment> rawWallSegments, IReadOnlyList<WallContourSourceSegment> columnAxisSegments, GridFloodFill? floodGrid) =
            PerimeterElementFinder.FindPerimeterElements(collected);

        if (perimeterElementIdList.Count == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        PlanHostSnapshot hosts = PlanHostSnapshot.Collect(view, cutZ);
        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines =
            BuildPerimeterOffsetLines(view, rawWallSegments, columnAxisSegments, floodGrid, hosts);
        RoomCollection roomCollection = CollectRooms(view, collected, log, hosts);
        List<RoomLine> roomLines = roomCollection.Lines;
        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension", () =>
            {
                _ = PlanDebugLineHelper.RemovePreviousDebugLines(
                    doc, view, log.Logger, DimensionLayoutDebug.DebugStyleNames);
                // Стили не удаляем: Revit не переживает Delete+NewSubcategory того же имени
                // в одной TX — подкатегории пропадают, хотя DetailLine уже нарисованы.

                TextOutlineSizing outlineSizing = textWidthMeasurer.MeasureReferenceOutline();
                List<TextOutline> lockedOutlines = ExistingLinearDimensionCleaner.Apply(view, outlineSizing);
                var layout = new DimensionTextLayoutSession(
                    textWidthMeasurer,
                    roomCollection.HostSnapshot,
                    lockedOutlines,
                    log.Logger,
                    textLayoutOptions);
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
                        contourLine.BoundElementIds,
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
                        CollectBoundElementIds(roomLine),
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
                    PlaceDimension(view, layout, log.Logger, request.Line, request.Ids, request.Type, request.Layout);
                }

                DimensionLayoutDebug.DrawPlacedOutlines(view, log.Logger, layout.PlacedOutlines, cutZ);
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

    private static void PlaceDimension(
        View view,
        DimensionTextLayoutSession layout,
        ILogger? logger,
        Line line,
        IReadOnlyList<long> ids,
        DimensionType type,
        DimensionTextLayoutContext context)
    {
        Dimension? dimension = PlanLineDimensioner.TryCreate(view, line, ids, type, logger);
        if (dimension is null)
        {
            return;
        }

        var layoutSegments = new List<DimensionTextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        if (!DimensionTextPositions.TryReadLayoutSegments(dimension, layoutSegments, handles))
        {
            return;
        }

        layout.Place(dimension, context, layoutSegments, handles);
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

    // Периметр: контур (шаг 3) → offset наружу. Hang не образмериваются и не рисуются.
    private static IReadOnlyList<PerimeterContour.ContourLine> BuildPerimeterOffsetLines(
        View view,
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments,
        GridFloodFill? floodGrid,
        PlanHostSnapshot hosts)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            rawWallSegments,
            columnAxisSegments,
            view,
            hosts);
        return PerimeterContourOffset.Apply(result.ContourLines, floodGrid).Lines;
    }

    private static IReadOnlyList<long> CollectBoundElementIds(RoomLine line)
    {
        var ids = new SortedSet<long>();
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.BoundaryElementId == ElementId.InvalidElementId)
            {
                continue;
            }

            _ = ids.Add(TopologyXyz.GetRawElementId(segment.BoundaryElementId));
        }

        return [.. ids];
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
