using Autodesk.Revit.DB;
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

        PlanHostSnapshot hosts = PlanHostSnapshot.Collect(view, cutZ);
        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines =
            PerimeterPipeline.Build(view, collected, hosts);

        if (perimeterLines.Count == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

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
                DimensionPlacement.Batch batch = DimensionPlacement.Build(
                    perimeterLines, roomLines, options, view);
                foreach (DimensionPlacementLine placement in DimensionPlacer.Plan(batch.Perimeter, batch.Rooms))
                {
                    DimensionPlacementRequest request = batch.Requests[placement.SourceIndex];
                    DimensionCreator.Place(
                        view, layout, log.Logger, request.Line, request.Ids, request.Type, request.Layout);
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
        // RB TX снаружи; геометрия границ — RoomBoundaryPipeline.Build (02→07 + Attach).
        return new RoomCollection(RoomBoundaryPipeline.Build(view, hosts, log), hosts);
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
