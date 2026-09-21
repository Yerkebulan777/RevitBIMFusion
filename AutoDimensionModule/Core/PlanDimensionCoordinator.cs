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

    private static readonly Color _stageLineColor = new(0, 0, 255);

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

            IList<Element> collected = DimensionRunProfile.Time(
                "collection",
                () => ViewHelper.CollectVisibleElements(doc, view, _collectCategories));

            PlanHostSnapshot hosts = DimensionRunProfile.Time(
                "PlanHostSnapshot",
                () => PlanHostSnapshot.Collect(view, PlanDimensionSettings.CutZ));

            return stop == AutoDimensionStop.Full
                ? ExecuteFull(uidoc, view, collected, hosts)
                : ExecuteStage(doc, view, collected, hosts, stop);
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

    private static DimensionResult ExecuteStage(
        Document doc,
        ViewPlan view,
        IList<Element> collected,
        PlanHostSnapshot hosts,
        AutoDimensionStop stop)
    {
        if (stop == AutoDimensionStop.Perimeter)
        {
            IReadOnlyList<ContourLine> perimeterLines = DimensionRunProfile.Time(
                "perimeter",
                () => BuildPerimeter(view, collected, hosts));
            return perimeterLines.Count == 0
                ? DimensionResult.Failure("No exterior perimeter elements found.")
                : DrawStageLines(
                    doc,
                    view,
                    perimeterLines.Select(static line => line.Geometry),
                    "Не удалось зафиксировать линии периметра.");
        }

        return DrawStageLines(
            doc,
            view,
            RoomGeometry(CollectRooms(view, collected, hosts, stop)),
            "Не удалось зафиксировать линии помещений.");
    }

    private static DimensionResult ExecuteFull(
        UIDocument uidoc,
        ViewPlan view,
        IList<Element> collected,
        PlanHostSnapshot hosts)
    {
        Document doc = view.Document;
        IReadOnlyList<ContourLine> perimeterLines = DimensionRunProfile.Time(
            "perimeter",
            () => BuildPerimeter(view, collected, hosts));
        if (perimeterLines.Count == 0)
        {
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        List<RoomLine> roomLines = CollectRooms(view, collected, hosts, AutoDimensionStop.Full);
        List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);
        LabelViewApplyResult layoutResult = LabelApply.Summarize([], abortTransaction: false);

        if (TransactionHelper.TryTransactionGroup(doc, "AutoDIM 5", () =>
            {
                DimensionTextLayoutSession layout = DimensionRunProfile.Time(
                    "dimension creation",
                    () => TransactionHelper.CreateTransaction(doc, "Create Dimensions", () =>
                    {
                        DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: _debugStyleNames);
                        _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.HorizontalType);
                        _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.VerticalType);

                        List<TextOutline> lockedOutlines = ExistingLinearDimensionPolicy.Apply(view);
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

    // Finder → Contour (сдвиг на наружную грань + замыкание углов + Id по Outline) → Offset;
    // floodGrid не выходит наружу, но нужен обоим шагам для знака «наружу».
    private static IReadOnlyList<ContourLine> BuildPerimeter(View view, IList<Element> collected, PlanHostSnapshot hosts)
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

    // TX: RB on у видимых ≥ 100 мм (и утеплителя) остаётся в модели. Commit даёт авто-regen
    // помещений. Явный Document.Regenerate не нужен. Размеры — отдельная TX.
    // Если все кандидаты уже on — транзакцию не открываем.
    private static List<RoomLine> CollectRooms(
        ViewPlan view,
        IList<Element> collected,
        PlanHostSnapshot hosts,
        AutoDimensionStop stop)
    {
        IReadOnlyList<Wall> pending = DimensionRunProfile.Time(
            "RoomBounding.scan",
            () => RoomBoundingFilter.CollectPending(collected, view));
        if (pending.Count > 0)
        {
            DimensionRunProfile.Time(
                "RoomBounding.tx",
                () => _ = TransactionHelper.CreateTransaction(
                    view.Document,
                    "Room Bounding",
                    () => RoomBoundingFilter.Enable(pending)));
        }
        else
        {
            DimensionRunProfile.Note("RoomBounding skipped");
        }

        return DimensionRunProfile.Time("RoomBoundaryPipeline", () => RoomBoundaryPipeline.Build(view, hosts, stop));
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
        string failureMessage)
    {
        bool committed = TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
        {
            DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: _debugStyleNames);
            DebugLineHelper.PlanDebugLineAppearance appearance = DebugLineHelper.CreateAppearance(
                view,
                StageDebugStyleName,
                _stageLineColor,
                lineWeight: 5);
            foreach (Line line in lines)
            {
                DebugLineHelper.TryDraw(doc, view, line, appearance);
            }
        });
        return committed
            ? DimensionResult.Success()
            : DimensionResult.Failure(failureMessage);
    }

    private static IEnumerable<Line> RoomGeometry(IReadOnlyList<RoomLine> lines)
    {
        foreach (RoomLine line in lines)
        {
            if (line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry)
            {
                yield return geometry;
            }
        }
    }
}
