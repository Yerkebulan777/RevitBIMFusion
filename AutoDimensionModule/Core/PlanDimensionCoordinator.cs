using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using AutoDimensionModule.Ui;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;

namespace AutoDimensionModule.Core;

public static class PlanDimensionCoordinator
{
    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public static DimensionResult Execute(UIDocument uidoc, ViewPlan view)
    {
        Document doc = view.Document;

        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);

        if (dimensionTypes.Count == 0)
        {
            return DimensionResult.Failure("Не удалось найти ни одного типа для линейных размеров.");
        }

        {
            var dialog = new PlanDimensionDialog(dimensionTypes);
            if (dialog.ShowDialog() != true
                || dialog.HorizontalDimensionType is not DimensionType horizontalType
                || dialog.VerticalDimensionType is not DimensionType verticalType)
            {
                return DimensionResult.Cancelled();
            }

            PlanDimensionSettings.CutZ = LevelHelper.GetCutPlaneElevation(view);
            PlanDimensionSettings.HorizontalType = horizontalType;
            PlanDimensionSettings.VerticalType = verticalType;
        }

        var totalTime = Stopwatch.StartNew();
        try
        {
            GeometryHelper.ClearRoomPolygonCache();
            var preparationTime = Stopwatch.StartNew();

            IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

            var hosts = PlanHostSnapshot.Collect(view, PlanDimensionSettings.CutZ);

            IReadOnlyList<ContourLine> perimeterLines = BuildPerimeter(view, collected, hosts);

            if (perimeterLines.Count == 0)
            {
                return DimensionResult.Failure("No exterior perimeter elements found.");
            }

            List<RoomLine> roomLines = CollectRooms(view, collected, hosts);
            List<ElementId> perimeterElementIds = CollectPerimeterElementIds(doc, perimeterLines);
            preparationTime.Stop();

            LabelViewApplyResult layoutResult = ExecuteDimensionLayout(doc, view, hosts, perimeterLines, roomLines);
            uidoc.Selection.SetElementIds(perimeterElementIds);

            totalTime.Stop();
            string message = $"Auto Dimension: total {totalTime.Elapsed.TotalMilliseconds:F1} мс; preparation {preparationTime.Elapsed.TotalMilliseconds:F1} мс.";
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(PlanDimensionCoordinator), message, null);
            return ToDimensionResult(layoutResult);
        }
        catch (InvalidOperationException ex)
        {
            return DimensionResult.Failure(ex.Message);
        }
        finally
        {
            GeometryHelper.ClearRoomPolygonCache();
            PlanDimensionSettings.Clear();
        }
    }

    private static LabelViewApplyResult ExecuteDimensionLayout(Document doc, ViewPlan view, PlanHostSnapshot hosts, IReadOnlyList<ContourLine> perimeterLines, IReadOnlyList<RoomLine> roomLines)
    {
        using TransactionGroup group = new(doc, "Auto Dimension");
        if (group.Start() != TransactionStatus.Started)
        {
            throw new InvalidOperationException("Не удалось начать группу транзакций размеров.");
        }

        try
        {
            List<TextOutline> lockedOutlines = [];
            DimensionPlacementBatch placement = new([], TimeSpan.Zero);
            var createTransactionTime = Stopwatch.StartNew();
            bool created = TransactionHelper.CreateTransaction(doc, "Auto Dimension Create", () =>
            {
#if DEBUG
                DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: DimensionTextLayoutSession.DebugStyleNames);
#endif
                _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.HorizontalType);
                _ = TextShiftHelper.TryEnableTypeLeader(PlanDimensionSettings.VerticalType);
                lockedOutlines = ExistingLinearDimensionPolicy.Apply(view);
                placement = DimensionPlacement.CreateDimensionsInOrder(view, perimeterLines, roomLines);
            });
            createTransactionTime.Stop();
            if (!created)
            {
                throw new InvalidOperationException("Не удалось зафиксировать создание размеров.");
            }

            var layout = new DimensionTextLayoutSession(view.Scale, hosts, lockedOutlines);
            var snapshotTime = Stopwatch.StartNew();
            for (int i = 0; i < placement.Dimensions.Count; i++)
            {
                CreatedDimension createdDimension = placement.Dimensions[i];
                layout.Snapshot(createdDimension.Dimension, createdDimension.Layout);
            }

            snapshotTime.Stop();
            var solveTime = Stopwatch.StartNew();
            LabelLayoutResult plan = layout.Solve();
            solveTime.Stop();

            LabelViewApplyResult layoutResult = LabelApply.Summarize([], abortTransaction: false);
            TimeSpan debugTime = TimeSpan.Zero;
            var applyTransactionTime = Stopwatch.StartNew();
            bool applied = TransactionHelper.CreateTransaction(doc, "Auto Dimension Apply", () =>
            {
                layoutResult = layout.Apply(plan);
                if (layoutResult.AbortTransaction)
                {
                    throw new InvalidOperationException(layoutResult.Message);
                }

#if DEBUG
                var debugWatch = Stopwatch.StartNew();
                layout.DrawPlacedOutlines(view);
                debugWatch.Stop();
                debugTime = debugWatch.Elapsed;
#endif
            });
            applyTransactionTime.Stop();
            if (!applied)
            {
                throw new InvalidOperationException("Не удалось зафиксировать расстановку размерного текста.");
            }

            var assimilateTime = Stopwatch.StartNew();
            TransactionStatus groupStatus = group.Assimilate();
            assimilateTime.Stop();
            if (groupStatus != TransactionStatus.Committed)
            {
                throw new InvalidOperationException("Не удалось зафиксировать группу транзакций размеров.");
            }

            string message = $"Dimension phases: create dimension {placement.CreateTime.TotalMilliseconds:F1} мс; Create TX {createTransactionTime.Elapsed.TotalMilliseconds:F1} мс; snapshot {snapshotTime.Elapsed.TotalMilliseconds:F1} мс; solve outside TX {solveTime.Elapsed.TotalMilliseconds:F1} мс; Apply TX {applyTransactionTime.Elapsed.TotalMilliseconds:F1} мс; group assimilate {assimilateTime.Elapsed.TotalMilliseconds:F1} мс; debug {debugTime.TotalMilliseconds:F1} мс; explicit Regenerate 0.";
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(PlanDimensionCoordinator), message, null);
            return layoutResult;
        }
        finally
        {
            if (group.GetStatus() == TransactionStatus.Started)
            {
                _ = group.RollBack();
            }
        }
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

        return elementIds.Count == 0
            ? []
            : PerimeterContourOffset.Apply(
                PerimeterContour.Build(rawWallSegments, columnAxisSegments, view, hosts, floodGrid),
                floodGrid);
    }

    // TX: RB on у видимых ≥ 100 мм (и утеплителя) остаётся в модели. Commit даёт авто-regen
    // помещений. Явный Document.Regenerate не нужен. Размеры — отдельная TX.
    private static List<RoomLine> CollectRooms(ViewPlan view, IList<Element> collected, PlanHostSnapshot hosts)
    {
        _ = TransactionHelper.CreateTransaction(view.Document, "Room Bounding", () => RoomBoundingFilter.Apply(collected, view));
        // RB TX снаружи; геометрия границ — RoomBoundaryPipeline.Build (02→07 + Attach).
        return RoomBoundaryPipeline.Build(view, hosts);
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
