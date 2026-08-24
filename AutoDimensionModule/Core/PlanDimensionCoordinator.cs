using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Ui;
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
            options.VerticalDimensionType);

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

        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines =
            BuildPerimeterOffsetLines(view, perimeterFindResult);
        List<RoomLine> roomLines = CollectRooms(view, collected, log);
        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension", () =>
            {
                _ = PlanDebugLineHelper.RemovePreviousDebugLines(
                    doc, view, log.Logger, [.. DebugWorksets.StyleNames, .. DebugWorksets.PreviousStyleNames]);
                // Стили 01/07 не удаляем: Revit не переживает Delete+NewSubcategory того же имени
                // в одной TX — подкатегории пропадают, хотя DetailLine уже нарисованы.
                DrawFinalDebugLines(view, perimeterLines, roomLines, log.Logger);
                TryHideDimensions(view, log.Logger);

                PlanLineDimensioner.RemovePrevious(
                    doc, view, [options.HorizontalDimensionType, options.VerticalDimensionType], log.Logger);

                int created = 0;
                int skip = 0;
                foreach (PerimeterContour.ContourLine contourLine in perimeterLines)
                {
                    DimensionType dimensionType = options.ForDirection(contourLine.Geometry.Direction);
                    Tally(
                        PlanLineDimensioner.TryCreate(
                            view, contourLine.Geometry, contourLine.DimensionElementIds, dimensionType, log.Logger),
                        contourLine.Geometry.Direction,
                        textShiftSizings[dimensionType.Id]);
                }

                foreach (RoomLine roomLine in roomLines)
                {
                    if (!TryBuildDimensionLine(view, roomLine, out Line dimLine))
                    {
                        skip++;
                        continue;
                    }

                    DimensionType dimensionType = options.ForDirection(dimLine.Direction);
                    Tally(
                        PlanLineDimensioner.TryCreate(
                            view, dimLine, roomLine.DimensionElementIds, dimensionType, log.Logger),
                        dimLine.Direction,
                        textShiftSizings[dimensionType.Id]);
                }

                log.Logger?.LogInformation("dimensions: created {Created}, skip {Skip}", created, skip);

                void Tally(Dimension? dimension, XYZ direction, DimensionTextShiftSizing textShiftSizing)
                {
                    if (dimension is not null)
                    {
                        DimensionTextShiftHelper.ShiftOverflowingEndTexts(
                            dimension,
                            textShiftSizing.MeasureWidth,
                            extraGapModelFt: 0,
                            preferredAlong: direction,
                            logger: log.Logger);
                        created++;
                    }
                    else
                    {
                        skip++;
                    }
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

        GeometryHelper.LogRoomSideNormalSummary(log.Logger);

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

    // Дебаг: размеры на виде мешают смотреть выделенные стены/колонны offset-сторон.
    // Шаблон вида, который блокирует ВГ, пропускаем молча — как TryHideLineStyles.
    private static void TryHideDimensions(View view, ILogger? logger)
    {
        var category = Category.GetCategory(view.Document, BuiltInCategory.OST_Dimensions);
        if (category is null || !view.CanCategoryBeHidden(category.Id) || view.GetCategoryHidden(category.Id))
        {
            return;
        }

        try
        {
            view.SetCategoryHidden(category.Id, true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogDebug(ex, "debug: cannot hide Dimensions on view {ViewId}", view.Id);
        }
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

        int perimeterDrawn = DrawContourDebugLines(
            view, perimeterLines, DebugWorksets.PerimeterColor, perimeterStyle, logger);
        int roomDrawn = DrawRoomDebugLines(view, roomLines, finalStyle, logger);
        logger?.LogDebug("debug-линии: perimeter {Perimeter}, rooms {Room}", perimeterDrawn, roomDrawn);
    }

    private static int DrawContourDebugLines(
        View view,
        IReadOnlyList<PerimeterContour.ContourLine> lines,
        Color color,
        ElementId lineStyleId,
        ILogger? logger)
    {
        int drawn = 0;
        foreach (PerimeterContour.ContourLine contourLine in lines)
        {
            if (PlanDebugLineHelper.TryDraw(
                    view.Document,
                    view,
                    contourLine.Geometry,
                    color,
                    PlanDebugLineHelper.ThinWeight,
                    logger,
                    out _,
                    "perimeter contour",
                    lineStyleId: lineStyleId))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static int DrawRoomDebugLines(
        View view, List<RoomLine> lines, ElementId lineStyleId, ILogger? logger)
    {
        int drawn = 0;
        foreach (RoomLine roomLine in lines)
        {
            if (!TryBuildDimensionLine(view, roomLine, out Line dimLine))
            {
                continue;
            }

            if (PlanDebugLineHelper.TryDraw(
                    view.Document,
                    view,
                    dimLine,
                    DebugWorksets.FinalColor,
                    PlanDebugLineHelper.ThinWeight,
                    logger,
                    out _,
                    "room-lines: room",
                    lineStyleId: lineStyleId))
            {
                drawn++;
            }
        }

        return drawn;
    }

    // Периметр: контур (шаг 3) → offset наружу. Hang не образмериваются и не рисуются.
    private static IReadOnlyList<PerimeterContour.ContourLine> BuildPerimeterOffsetLines(
        View view, PerimeterFindResult perimeter)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view);
        return PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid).Lines;
    }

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

    // Группа: Commit RB (авто-regen помещений) → сбор IFC в памяти → RollBack группы.
    // Явный Document.Regenerate не нужен. Размеры — отдельная TX.
    private static List<RoomLine> CollectRooms(
        ViewPlan view, IList<Element> collected, DimLog log)
    {
        Document doc = view.Document;
        using TransactionGroup group = new(doc, "Temp room bounding");
        bool grouped = group.Start() == TransactionStatus.Started;
        if (!grouped)
        {
            log.Logger?.LogWarning("RB TX group failed to start; using current Room Bounding");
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

    // Один проход 2–7: 02 CollectBoundaryLines (finish + local merge) → 03 offset + дотяг →
    // 06 merge → 07 hole-пары + shared/вложенные + длина/вес + уникальные Id (финал).
    private static List<RoomLine> CollectRoomBoundaries(ViewPlan view, DimLog log)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        (List<RoomLine> finish, List<RoomLine> localMerged) =
            RoomBoundaryCollector.CollectBoundaryLines(rooms, view, log);
        log.Flush(finish.Count, localMerged.Count);

        List<RoomLine> offset = RoomOffsetLineBuilder.ApplyOffset(localMerged, log);
        List<RoomLine> extended = RoomLineWallExtender.Extend(offset, view);
        List<RoomLine> crossMerged = RoomLineMerger.Merge(extended);
        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, view, log);
        List<RoomLine> culled = RoomBoundaryFilter.Apply(holeResolved, log);
        return RoomLineDimensionIdCollector.Attach(culled, view);
    }

    private static List<DimensionType> CollectLinearDimensionTypes(Document doc)
        => DimensionHelper.GetLinearDimensionTypes(doc)
            .Where(type => type.Name != "Стиль линейных размеров")
            .OrderBy(type => type.Name, new AlphanumComparatorFastString())
            .ToList();

    private static Dictionary<ElementId, DimensionTextShiftSizing> CreateTextShiftSizings(DimensionType horizontalDimensionType, DimensionType verticalDimensionType)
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
                        clearance?.AsDouble() ?? DefaultDimensionTextClearanceFt));
            }
        }

        return result;
    }
}
