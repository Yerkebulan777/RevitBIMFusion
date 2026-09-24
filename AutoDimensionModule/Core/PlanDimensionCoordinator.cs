using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using AutoDimensionModule.Ui;
using CommonUtils.Helpers;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class PlanDimensionCoordinator
{
#if DEBUG
    private static readonly string[] _createCleanup =
    [
        DimLineStyles.Text,
        "14 DIM Text",
        .. DimensionTextLayoutSession.DebugStyleNames,
    ];
#else
    private static readonly string[] _createCleanup = [DimLineStyles.Text, "14 DIM Text"];
#endif

    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    // useSavedTypes: типы H/V из AutoDimension.xml без диалога (повторный Run из Settings);
    // нет файла или типа в документе — диалог, как обычно.
    public static DimensionResult Execute(UIDocument uidoc, ViewPlan view, bool useSavedTypes = false)
    {
        Document doc = view.Document;
        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);

        if (dimensionTypes.Count == 0)
        {
            return DimensionResult.Failure("Не удалось найти ни одного типа для линейных размеров.");
        }

        if (PickTypes(dimensionTypes, useSavedTypes) is not (DimensionType horizontalType, DimensionType verticalType))
        {
            return DimensionResult.Cancelled();
        }

        PlanDimensionSettings.HorizontalType = horizontalType;
        PlanDimensionSettings.VerticalType = verticalType;
        PlanDimensionSettings.CutZ = LevelHelper.GetCutPlaneElevation(view);

        // Файл читается на каждом прогоне: правка в окне Settings действует без перезапуска Revit.
        DimensionAlgorithmSettings algorithm = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        algorithm.Apply();

        try
        {
            DimensionRunProfile.Reset();
            DimLineJournal.Reset();
            GeometryHelper.ClearRoomPolygonCache();
            return ExecuteFull(uidoc, view, algorithm);
        }
        catch (InvalidOperationException ex)
        {
            return DimensionResult.Failure(ex.Message);
        }
        finally
        {
            DimensionRunProfile.Write();
            DimLineJournal.Write();
            DimLineJournal.Reset();
            GeometryHelper.ClearRoomPolygonCache();
            PlanDimensionSettings.Clear();
        }
    }

    private static (DimensionType Horizontal, DimensionType Vertical)? PickTypes(List<DimensionType> types, bool useSavedTypes)
    {
        if (useSavedTypes && FindSavedTypes(types) is { } saved)
        {
            return saved;
        }

        var dialog = new PlanDimensionDialog(types);
        return dialog.ShowDialog() == true
            && dialog.HorizontalDimensionType is DimensionType horizontal
            && dialog.VerticalDimensionType is DimensionType vertical
            ? (horizontal, vertical)
            : null;
    }

    private static (DimensionType Horizontal, DimensionType Vertical)? FindSavedTypes(List<DimensionType> types)
    {
        if (PlanDimensionTypePreferences.TryLoad(PlanDimensionTypePreferences.FilePath) is not PlanDimensionTypeNames names)
        {
            return null;
        }

        DimensionType? horizontal = types.FirstOrDefault(type => type.Name == names.Horizontal);
        DimensionType? vertical = types.FirstOrDefault(type => type.Name == names.Vertical);
        return horizontal is not null && vertical is not null ? (horizontal, vertical) : null;
    }

    // Delete commits before flood/rooms so old dimension elements are not retained.
    private static (PlanHostSnapshot Hosts, List<TextOutline> LockedOutlines) PreparePlan(Document doc, ViewPlan view)
    {
        List<TextOutline> lockedOutlines = DimensionRunProfile.Time(
            "ExistingLinearDimensionPolicy",
            () => TransactionHelper.CreateTransaction(
                doc,
                "Delete Existing Dimensions",
                () => ExistingLinearDimensionPolicy.Apply(view)));
        PlanHostSnapshot hosts = DimensionRunProfile.Time(
            "PlanHostSnapshot",
            () => PlanHostSnapshot.Collect(view, PlanDimensionSettings.CutZ));
        return (hosts, lockedOutlines);
    }

    private static IList<Element> CollectVisiblePlanElements(Document doc, ViewPlan view)
        => DimensionRunProfile.Time(
            "collection",
            () => ViewHelper.CollectVisibleElements(doc, view, _collectCategories));

    private static DimensionResult ExecuteFull(UIDocument uidoc, ViewPlan view, DimensionAlgorithmSettings algorithm)
    {
        Document doc = view.Document;
        (PlanHostSnapshot hosts, List<TextOutline> lockedOutlines) = PreparePlan(doc, view);
        IList<Element> collected = CollectVisiblePlanElements(doc, view);
        List<DimLine> perimeterLines = DimensionRunProfile.Time(
            "perimeter",
            () => BuildPerimeter(view, collected, hosts).ToList());
        if (perimeterLines.Count == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        (List<DimLine> roomLines, perimeterLines) = DimensionRunProfile.Time(
            "RoomBoundaryPipeline",
            () => RoomBoundaryPipeline.Build(view, hosts, algorithm, perimeterLines));
        if (!TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
            {
                DimLineJournal.Draw(doc, view, roomLines);
                DimStyleToggle.ShowLayers(doc, view, algorithm.Shown);
            }))
        {
            return DimensionResult.Failure("Не удалось зафиксировать линии этапов.");
        }

        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);
        LabelViewApplyResult layoutResult = LabelApply.Summarize([], abortTransaction: false);

        if (TransactionHelper.TryTransactionGroup(doc, "AUTODIM", () =>
            {
                DimensionTextLayoutSession layout = DimensionRunProfile.Time(
                    "dimension creation",
                    () => TransactionHelper.CreateTransaction(doc, "Create Dimensions", () =>
                    {
                        DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: _createCleanup);
                        DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), shown: true);
                        _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.HorizontalType);
                        _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.VerticalType);

                        var session = new DimensionTextLayoutSession(view.Scale, hosts, lockedOutlines);
                        _ = DimensionRunProfile.Time(
                            "PlanLineDimensioner",
                            () => DimensionPlacement.CreateDimensionsInOrder(view, session, perimeterLines, roomLines));
                        DebugLineHelper.PlanDebugLineAppearance text = DimLineJournal.StageAppearance(view, DimLineStyles.Text);
                        session.DrawTextContours(view, text);
                        DimLineJournal.HideStage(view, text);
                        return session;
                    }));

                DimensionRunProfile.Time("text.Snapshot", layout.Snapshot);
                LabelLayoutResult solved = DimensionRunProfile.Time("text.Solve", layout.Solve);
                layoutResult = DimensionRunProfile.Time(
                    "text.Apply",
                    () => TransactionHelper.CreateTransaction(doc, "Apply Dimension Text", () =>
                        layout.Apply(solved)));
                return !layoutResult.AbortTransaction;
            }))
        {
            uidoc.Selection.SetElementIds(perimeterElementIds);
            _ = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
                DimStyleToggle.SetDimensionsAndRooms(doc, view, algorithm.DimensionsShown, algorithm.RoomsShown));
            return ToDimensionResult(layoutResult);
        }

        return DimensionResult.Failure("Не удалось зафиксировать транзакцию размеров.");
    }

    // Id offset-сторон контура: только коллизия с Outline-полосой линии (в углах Id соседних
    // сторон дублируются). Разделители помещений сюда не входят. Нулевые и уже удалённые
    // пропускаем — SetElementIds падает.
    private static List<ElementId> CollectPerimeterElementIds(Document doc, IReadOnlyList<DimLine> lines)
    {
        var ids = new HashSet<ElementId>();
        foreach (DimLine line in lines)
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

    // Finder → Contour (сдвиг на наружную грань + замыкание углов + Id по Outline) → Offset;
    // floodGrid не выходит наружу, но нужен обоим шагам для знака «наружу».
    private static IReadOnlyList<DimLine> BuildPerimeter(View view, IList<Element> collected, PlanHostSnapshot hosts)
    {
        (IReadOnlyList<ElementId>? elementIds, IReadOnlyList<GeometryUtils.WallContourSourceSegment>? rawWallSegments, IReadOnlyList<GeometryUtils.WallContourSourceSegment>? columnAxisSegments, GridFloodFill? floodGrid) = PerimeterElementFinder.FindPerimeterElements(collected, hosts.CutElevation);
        if (floodGrid is not null)
        {
            DimensionRunProfile.Note("GridFloodFill.size " + floodGrid.Cols + "x" + floodGrid.Rows);
        }

        if (elementIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<DimLine> contour = PerimeterContour.Build(rawWallSegments, columnAxisSegments, view, hosts, floodGrid);
        DimLineJournal.Snap(DimLineStyles.Contour, contour);
        IReadOnlyList<DimLine> offset = PerimeterContourOffset.Apply(contour, floodGrid);
        DimLineJournal.Snap(DimLineStyles.Perim, offset);
        return offset;
    }

    private static List<DimensionType> CollectLinearDimensionTypes(Document doc)
        => DimensionHelper.GetLinearDimensionTypes(doc)
            .Where(type => type.Name != "Стиль линейных размеров")
            .OrderBy(type => type.Name, NaturalStringComparer.Instance)
            .ToList();

    private static DimensionResult ToDimensionResult(LabelViewApplyResult layout)
    {
        if (layout.Succeeded)
        {
            return DimensionResult.Success();
        }

        if (layout.Partial)
        {
            return DimensionResult.Partial(layout.Message);
        }

        return DimensionResult.Failure(layout.Message);
    }
}
