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
    internal const string StageDebugStyleName = "11 DIM Stage";

#if DEBUG
    private static readonly string[] _debugStyleNames = [StageDebugStyleName, .. DimensionTextLayoutSession.DebugStyleNames];
#else
    private static readonly string[] _debugStyleNames = [StageDebugStyleName];
#endif

    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public static DimensionResult Execute(UIDocument uidoc, ViewPlan view, AutoDimensionStop stop)
    {
        Document doc = view.Document;

        if (stop == AutoDimensionStop.Full)
        {
            List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);

            if (dimensionTypes.Count == 0)
            {
                return DimensionResult.Failure("Не удалось найти ни одного типа для линейных размеров.");
            }

            var dialog = new PlanDimensionDialog(dimensionTypes);
            if (dialog.ShowDialog() != true
                || dialog.HorizontalDimensionType is not DimensionType horizontalType
                || dialog.VerticalDimensionType is not DimensionType verticalType)
            {
                return DimensionResult.Cancelled();
            }

            PlanDimensionSettings.HorizontalType = horizontalType;
            PlanDimensionSettings.VerticalType = verticalType;
        }

        PlanDimensionSettings.CutZ = LevelHelper.GetCutPlaneElevation(view);

        try
        {
            DimensionRunProfile.Reset();
            GeometryHelper.ClearRoomPolygonCache();
            return stop == AutoDimensionStop.Full
                ? ExecuteFull(uidoc, view)
                : ExecuteStage(doc, view, stop);
        }
        catch (InvalidOperationException ex)
        {
            return DimensionResult.Failure(ex.Message);
        }
        finally
        {
            DimensionRunProfile.Write();
            GeometryHelper.ClearRoomPolygonCache();
            PlanDimensionSettings.Clear();
        }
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

    private static DimensionResult ExecuteStage(Document doc, ViewPlan view, AutoDimensionStop stop)
    {
        (PlanHostSnapshot hosts, _) = PreparePlan(doc, view);
        if (stop == AutoDimensionStop.Perimeter)
        {
            IList<Element> collected = CollectVisiblePlanElements(doc, view);
            IReadOnlyList<DimLine> perimeterLines = DimensionRunProfile.Time(
                "perimeter",
                () => BuildPerimeter(view, collected, hosts));
            return perimeterLines.Count == 0
                ? DimensionResult.Failure("No exterior perimeter elements found.")
                : DrawStageLines(
                    doc,
                    view,
                    perimeterLines.Select(static line => line.RequireGeometry()),
                    new Color(0, 0, 255),
                    "Не удалось зафиксировать линии периметра.");
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "RoomBoundaryPipeline",
            () => RoomBoundaryPipeline.Build(view, hosts, stop));
        return DrawRoomStageLines(
            doc,
            view,
            roomLines,
            "Не удалось зафиксировать линии помещений.");
    }

    private static DimensionResult ExecuteFull(UIDocument uidoc, ViewPlan view)
    {
        Document doc = view.Document;
        (PlanHostSnapshot hosts, List<TextOutline> lockedOutlines) = PreparePlan(doc, view);
        IList<Element> collected = CollectVisiblePlanElements(doc, view);
        IReadOnlyList<DimLine> perimeterLines = DimensionRunProfile.Time(
            "perimeter",
            () => BuildPerimeter(view, collected, hosts));
        if (perimeterLines.Count == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "RoomBoundaryPipeline",
            () => RoomBoundaryPipeline.Build(view, hosts, AutoDimensionStop.Full));
        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);
        LabelViewApplyResult layoutResult = LabelApply.Summarize([], abortTransaction: false);

        if (TransactionHelper.TryTransactionGroup(doc, "AutoDIM 6", () =>
            {
                DimensionTextLayoutSession layout = DimensionRunProfile.Time(
                    "dimension creation",
                    () => TransactionHelper.CreateTransaction(doc, "Create Dimensions", () =>
                    {
                        DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: _debugStyleNames);
                        _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.HorizontalType);
                        _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.VerticalType);

                        var session = new DimensionTextLayoutSession(view.Scale, hosts, lockedOutlines);
                        DimensionRunProfile.Time(
                            "PlanLineDimensioner",
                            () => DimensionPlacement.CreateDimensionsInOrder(view, session, perimeterLines, roomLines));
                        return session;
                    }));

                DimensionRunProfile.Time("text.Snapshot", layout.Snapshot);
                LabelLayoutResult solved = DimensionRunProfile.Time("text.Solve", layout.Solve);
                layoutResult = DimensionRunProfile.Time(
                    "text.Apply",
                    () => TransactionHelper.CreateTransaction(doc, "Apply Dimension Text", () =>
                        layout.Apply(view, solved)));
                return !layoutResult.AbortTransaction;
            }))
        {
            uidoc.Selection.SetElementIds(perimeterElementIds);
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

        return elementIds.Count == 0
            ? []
            : PerimeterContourOffset.Apply(
                PerimeterContour.Build(rawWallSegments, columnAxisSegments, view, hosts, floodGrid),
                floodGrid);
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

    private static DimensionResult DrawStageLines(
        Document doc,
        ViewPlan view,
        IEnumerable<Line> lines,
        Color color,
        string failureMessage)
        => CommitStageLines(doc, view, failureMessage, () =>
        {
            DebugLineHelper.PlanDebugLineAppearance appearance = DebugLineHelper.CreateAppearance(
                view,
                StageDebugStyleName,
                color,
                lineWeight: 5);
            foreach (Line line in lines)
            {
                DebugLineHelper.TryDraw(doc, view, line, appearance);
            }
        });

    private static DimensionResult DrawRoomStageLines(
        Document doc,
        ViewPlan view,
        IReadOnlyList<DimLine> lines,
        string failureMessage)
        => CommitStageLines(doc, view, failureMessage, () =>
        {
            var appearances = new Dictionary<BoundaryWeight, DebugLineHelper.PlanDebugLineAppearance>();
            foreach (DimLine line in lines)
            {
                if (line.TryToLine(PlanDimensionSettings.CutZ) is not Line geometry)
                {
                    continue;
                }

                if (!appearances.TryGetValue(line.Weight, out DebugLineHelper.PlanDebugLineAppearance appearance))
                {
                    appearance = DebugLineHelper.CreateAppearance(
                        view,
                        StageDebugStyleName,
                        line.Weight.StageDebugColor(),
                        lineWeight: 5);
                    appearances[line.Weight] = appearance;
                }

                DebugLineHelper.TryDraw(doc, view, geometry, appearance);
            }
        });

    private static DimensionResult CommitStageLines(
        Document doc,
        ViewPlan view,
        string failureMessage,
        Action draw)
    {
        bool committed = TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
        {
            DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: _debugStyleNames);
            draw();
        });
        return committed
            ? DimensionResult.Success()
            : DimensionResult.Failure(failureMessage);
    }
}
