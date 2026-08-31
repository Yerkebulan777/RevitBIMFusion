using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Ui;
using CommonUtils.Helpers;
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

        double cutZ = LevelHelper.GetCutPlaneElevation(view);

        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);
        if (dimensionTypes.Count == 0)
        {
            return DimensionResult.Failure("Не удалось найти ни одного типа для линейных размеров.");
        }

        PlanDimensionSettings settings = PlanDimensionSettingsStore.Load(logger);
        var dialog = new PlanDimensionDialog(dimensionTypes, settings, logger);
        if (dialog.ShowDialog() != true
            || dialog.HorizontalDimensionType is not DimensionType horizontalType
            || dialog.VerticalDimensionType is not DimensionType verticalType)
        {
            return DimensionResult.Cancelled();
        }

        settings.HorizontalDimensionTypeName = horizontalType.Name;
        settings.VerticalDimensionTypeName = verticalType.Name;

        PlanDimensionSettingsStore.Save(settings, logger);

        Dictionary<ElementId, DimensionTextShiftSizing> textShiftSizings = CreateTextShiftSizings(horizontalType, verticalType, view.Scale);

        var horizontalStyle = new DimensionTextWidthStyle(horizontalType, textShiftSizings[horizontalType.Id]);
        var verticalStyle = new DimensionTextWidthStyle(verticalType, textShiftSizings[verticalType.Id]);

        var textWidthMeasurer = new DimensionTextWidthMeasurer(doc, view, [horizontalStyle, verticalStyle,], logger);

        var log = new DimLog(logger);

        log.Logger?.LogInformation("=== AutoDimension: view {ViewId} ({Level}) ===", view.Id, view.GenLevel?.Name);
        log.Logger?.LogInformation("dimensions: horizontal {Horizontal}, vertical {Vertical}", horizontalType.Name, verticalType.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

        var hosts = PlanHostSnapshot.Collect(view, cutZ);

        IReadOnlyList<ContourLine> perimeterLines = BuildPerimeter(view, collected, hosts);

        if (perimeterLines.Count == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        List<RoomLine> roomLines = CollectRooms(view, collected, log, hosts);

        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension", () =>
            {
                PlanDebugLineHelper.RemovePreviousDebugLines(doc, view, log.Logger, [DimensionTextLayoutSession.PlacedOutlineName]);
                // Стили не удаляем: Revit не переживает Delete+NewSubcategory того же имени
                // в одной TX — подкатегории пропадают, хотя DetailLine уже нарисованы.

                TextOutlineSizing outlineSizing = textWidthMeasurer.MeasureReferenceOutline();

                List<TextOutline> lockedOutlines = ExistingLinearDimensionPolicy.Apply(view, outlineSizing, cutZ);

                var layout = new DimensionTextLayoutSession(textWidthMeasurer, hosts, lockedOutlines, log.Logger);

                DimensionPlacement.Place(view, layout, log.Logger, perimeterLines, roomLines, horizontalType, verticalType, cutZ);

                layout.DrawPlacedOutlines(view, cutZ);
            },
            log.Logger))
        {
            uidoc.Selection.SetElementIds(perimeterElementIds);
        }

        GeometryHelper.ClearRoomPolygonCache();

        return DimensionResult.Success();
    }

    // Id вдоль offset-сторон контура: BoundId ∪ сырые оси стен/колонн. Разделители
    // помещений сюда не входят. Нулевые и уже удалённые пропускаем — SetElementIds падает.
    private static List<ElementId> CollectPerimeterElementIds(Document doc, IReadOnlyList<ContourLine> lines)
    {
        var ids = new HashSet<ElementId>();
        foreach (ContourLine line in lines)
        {
            foreach (long rawId in line.DimensionElementIds)
            {
                if (rawId == 0)
                {
                    continue;
                }

                ElementId id = ElementIdHelper.Create(rawId);
                if (doc.GetElement(id) is not null)
                {
                    _ = ids.Add(id);
                }
            }
        }

        return [.. ids];
    }

    // Finder → Contour → Offset; floodGrid не выходит наружу.
    private static IReadOnlyList<ContourLine> BuildPerimeter(View view, IList<Element> collected, PlanHostSnapshot hosts)
    {
        var (elementIds, rawWallSegments, columnAxisSegments, floodGrid) =
            PerimeterElementFinder.FindPerimeterElements(collected, hosts.CutElevation);

        return elementIds.Count == 0
            ? []
            : PerimeterContourOffset.Apply(
                PerimeterContour.Build(rawWallSegments, columnAxisSegments, view, hosts),
                floodGrid);
    }

    // TX: RB on у видимых ≥ 100 мм (и утеплителя) остаётся в модели. Commit даёт авто-regen
    // помещений. Явный Document.Regenerate не нужен. Размеры — отдельная TX.
    private static List<RoomLine> CollectRooms(ViewPlan view, IList<Element> collected, DimLog log, PlanHostSnapshot hosts)
    {
        _ = TransactionHelper.CreateTransaction(view.Document, "Room Bounding", () => RoomBoundingFilter.Apply(collected, view), log.Logger);
        // RB TX снаружи; геометрия границ — RoomBoundaryPipeline.Build (02→07 + Attach).
        return RoomBoundaryPipeline.Build(view, hosts, log);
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
