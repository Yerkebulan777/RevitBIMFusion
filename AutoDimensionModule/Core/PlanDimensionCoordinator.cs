using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Core;

public static class PlanDimensionCoordinator
{
    private static readonly ILogger _logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(PlanDimensionCoordinator));
    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public static DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;
        _logger.LogInformation("Вид {ViewId}: «{ViewName}», масштаб 1:{Scale}.", view.Id, view.Name, view.Scale);
        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);

        if (dimensionTypes.Count == 0)
        {
            return Failure("Не удалось найти ни одного типа для линейных размеров.");
        }

        // Файл читается на каждом прогоне: правка в окне Settings действует без перезапуска Revit.
        DimensionAlgorithmSettings algorithm = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        if (FindSavedTypes(dimensionTypes, algorithm) is not (DimensionType horizontalType, DimensionType verticalType))
        {
            return Failure("Выберите типы размеров: AUTODIM → Settings.");
        }

        var run = new PlanViewRun(
            LevelHelper.GetCutPlaneElevation(view),
            horizontalType,
            verticalType,
            doc.Application.ShortCurveTolerance);
        algorithm.Apply();
        // DBG доступен при отладке хотя бы одного этапа; журнал фильтрует этапы отдельно.
        LogManager.MinimumLevel = algorithm.AnyDebugEnabled ? LogLevel.Debug : LogLevel.Information;

        try
        {
            DimensionRunProfile.Reset();
            DimLineJournal.Reset(algorithm.DebugEnabled);
            GeometryHelper.ClearRoomPolygonCache();
            return ExecuteFull(view, algorithm, run);
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message, ex);
        }
        finally
        {
            DimensionRunProfile.Write();
            DimLineJournal.Write();
            DimLineJournal.Reset();
            GeometryHelper.ClearRoomPolygonCache();
            LogManager.MinimumLevel = LogLevel.Information;
        }
    }

    private static (DimensionType Horizontal, DimensionType Vertical)? FindSavedTypes(
        List<DimensionType> types,
        DimensionAlgorithmSettings algorithm)
    {
        if (string.IsNullOrEmpty(algorithm.HorizontalTypeName) || string.IsNullOrEmpty(algorithm.VerticalTypeName))
        {
            return null;
        }

        DimensionType? horizontal = types.FirstOrDefault(type => type.Name == algorithm.HorizontalTypeName);
        DimensionType? vertical = types.FirstOrDefault(type => type.Name == algorithm.VerticalTypeName);
        return horizontal is not null && vertical is not null ? (horizontal, vertical) : null;
    }

    private static (List<DimLine> Rooms, List<DimLine> Perimeter) ApplyDuplicateLineFilter(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        Dictionary<int, PreparedDimensionReferences> prepared)
    {
        DimLine[] lines = [.. rooms, .. perimeter];
        CollectedReferences[] collected = CollectDuplicateCandidates(view, lines, cache, hosts, run);
        DuplicateLineFilter.Candidate[] raw = [.. collected.Select(static item => item.Raw)];
        string[][] excluded = DuplicateLineFilter.CrossingExclusions(raw);
        var candidates = new DuplicateLineFilter.Candidate[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            CollectedReferences item = collected[i];
            string[] excludedFaces = excluded[i];
            var miss = new Dictionary<long, string>(item.Miss);
            DimensionReferenceSelection.Result<PlanLineDimensioner.PickedFace> selected = DimensionReferenceSelection.Collect(
                lines[i], item.BoundIds, Select);
            string[] faces = [.. selected.Faces.Select(face => face.Reference.ConvertToStableRepresentation(view.Document)).Distinct()];
            string[] crossing = [.. faces.Where(item.Raw.CrossingFaces.Contains)];
            candidates[i] = item.Raw with { Ids = [.. selected.Ids], Faces = faces, CrossingFaces = crossing };
            prepared[lines[i].TraceId] = new PreparedDimensionReferences(selected.Faces, miss, selected.UsesParallelFallback);

            List<PlanLineDimensioner.PickedFace> Select(IReadOnlyList<long> ids)
            {
                List<PlanLineDimensioner.FaceCandidate> requested = [.. item.Faces.Where(face => ids.Contains(face.RawId))];
                bool[] mask = [.. requested.Select(face => excludedFaces.Contains(face.Face.Reference.ConvertToStableRepresentation(view.Document)))];
                return PlanLineDimensioner.SelectReferences(requested, miss, mask);
            }
        }

        DuplicateLineFilter.CandidateDecision[] decisions = DuplicateLineFilter.Apply(candidates);
        long[][] originalIds = [.. collected.Select(static item => item.Original.Ids)];
        string[][] originalFaces = [.. collected.Select(static item => item.Original.Faces)];
        var diagnostics = ReferenceLedger.CountSharedDuplicates(originalIds, originalFaces);
        var marked = new DimLine[lines.Length];
        var keptRooms = new List<DimLine>();
        var keptPerimeter = new List<DimLine>();
        for (int i = 0; i < lines.Length; i++)
        {
            DuplicateLineFilter.CandidateDecision decision = decisions[i];
            marked[i] = lines[i] with
            {
                DuplicateFaces = diagnostics.Counts[i],
                ReferenceFaceCount = originalFaces[i].Length,
                DuplicateWith = [.. diagnostics.Partners[i].Select(index => lines[index].TraceId).OrderBy(static id => id)],
                CrossingFaceReferences = candidates[i].CrossingFaces,
            };
            if (excluded[i].Length > 0)
            {
                DimLineJournal.Note(DimLineStyles.DupRef, "#" + lines[i].TraceId + " crossing: снято общих граней " + excluded[i].Length);
            }

            if (decision.Removal is DuplicateLineFilter.Removal removal)
            {
                NoteDuplicateRemoval(lines, i, removal);
            }
            else
            {
                (i < rooms.Count ? keptRooms : keptPerimeter).Add(marked[i]);
            }
        }

        // Снимок сохраняет удалённые линии; в размеры идут только оставшиеся.
        List<DimLine> markedRooms = [.. marked.Take(rooms.Count)];
        List<DimLine> markedPerimeter = [.. marked.Skip(rooms.Count)];
        DimLineJournal.Snap(DimLineStyles.DupRef, markedRooms, markedPerimeter);
        return (keptRooms, keptPerimeter);
    }

    private sealed record CollectedReferences(
        IReadOnlyList<long> BoundIds,
        List<PlanLineDimensioner.FaceCandidate> Faces,
        Dictionary<long, string> Miss,
        DuplicateLineFilter.Candidate Raw,
        DuplicateLineFilter.Candidate Original);

    private static CollectedReferences[] CollectDuplicateCandidates(
        View view, DimLine[] lines, PlanLineDimensioner.GeometryCache cache, PlanHostSnapshot hosts, PlanViewRun run)
    {
        var collected = new CollectedReferences[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            DimLine line = lines[i];
            IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
            long[] ids = line.PerpendicularOnly ? [.. bound.Union(line.StrippedIds)] : [.. bound];
            using Line? segment = run.ToLine(line);
            var miss = new Dictionary<long, string>();
            List<PlanLineDimensioner.FaceCandidate> all = segment is null
                ? []
                : PlanLineDimensioner.CollectCandidates(view, segment, ids, cache, miss);
            HashSet<long> crossingIds = segment is null ? [] : hosts.CrossingIds(segment);
            string[] crossingFaces = [.. all
                .Where(face => crossingIds.Contains(face.Face.HostId))
                .Select(face => face.Face.Reference.ConvertToStableRepresentation(view.Document))
                .Distinct()];
            string[] faces = [.. all
                .Select(face => face.Face.Reference.ConvertToStableRepresentation(view.Document))
                .Distinct()];
            // Счёт гарантирует выход RoomBoundaryPipeline (DimLineContext.EnsureScored).
            double score = line.Score!.Value.Total;
            var raw = new DuplicateLineFilter.Candidate(ids, faces, score, line.TraceId)
            {
                CrossingFaces = crossingFaces,
            };
            // Исходный подбор нужен только диагностике; Revit повторно не обходится.
            DimensionReferenceSelection.Result<PlanLineDimensioner.PickedFace> original = DimensionReferenceSelection.Collect(line, bound, Select);
            string[] originalFaces = [.. original.Faces.Select(face => face.Reference.ConvertToStableRepresentation(view.Document)).Distinct()];
            DuplicateLineFilter.Candidate originalCandidate = raw with { Ids = [.. original.Ids], Faces = originalFaces };
            collected[i] = new CollectedReferences(bound, all, miss, raw, originalCandidate);

            List<PlanLineDimensioner.PickedFace> Select(IReadOnlyList<long> requestedIds)
            {
                List<PlanLineDimensioner.FaceCandidate> requested = [.. all.Where(face => requestedIds.Contains(face.RawId))];
                return PlanLineDimensioner.SelectReferences(requested);
            }
        }

        return collected;
    }

    private static void NoteDuplicateRemoval(DimLine[] lines, int index, DuplicateLineFilter.Removal removal)
    {
        if (!DimLineJournal.IsDebugEnabled(DimStep.DupRef))
        {
            return;
        }

        string reason = removal.SameFaces ? "одинаковые грани, меньший общий счёт" : "грани покрыты частями нескольких линий";
        string total = lines[index].Score!.Value.Total.ToString("G17", CultureInfo.InvariantCulture);
        string covering = string.Join("; ", removal.CoveringLines.Select(CoveringLine));
        DimLineJournal.Note(DimLineStyles.DupRef, "#" + lines[index].TraceId + " remove: " + reason + " L=" + total + "; " + covering);

        string CoveringLine(int other)
        {
            string score = lines[other].Score!.Value.Total.ToString("G17", CultureInfo.InvariantCulture);
            return "#" + lines[other].TraceId + " L=" + score;
        }
    }

    // Линии и размеры прошлого прогона фиксируются до конвейера.
    private static (PlanHostSnapshot Hosts, List<TextOutline> LockedOutlines) PreparePlan(Document doc, ViewPlan view, double cutZ)
    {
        List<TextOutline> lockedOutlines = DimensionRunProfile.Time(
            "Удаление прошлых авторазмеров",
            () => TransactionHelper.CreateTransaction(
                doc,
                "Delete Previous AUTODIM",
                () =>
                {
                    DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: DimLineStyles.Previous);
                    return ExistingLinearDimensionPolicy.Apply(view, cutZ);
                }));
        PlanHostSnapshot hosts = DimensionRunProfile.Time(
            "Геометрия плана",
            () => PlanHostSnapshot.Collect(view, cutZ));
        return (hosts, lockedOutlines);
    }

    private static DimensionResult ExecuteFull(ViewPlan view, DimensionAlgorithmSettings algorithm, PlanViewRun run)
    {
        Document doc = view.Document;
        (PlanHostSnapshot hosts, List<TextOutline> lockedOutlines) = PreparePlan(doc, view, run.CutZ);
        // Геометрия тел хостов живёт до конца прогона: снимок освобождает её здесь.
        using PlanHostSnapshot snapshot = hosts;
        IList<Element> collected = DimensionRunProfile.Time(
            "Сбор элементов вида",
            () => ViewHelper.CollectVisibleElements(doc, view, _collectCategories));
        List<PlanWallAxes.Axis> thickWalls = RoomHoleTargetCollector.CollectThickWallAxes(view, run.CutZ);
        // Номера по порядку создания решают ничьи: периметр получает их первым.
        var traceIds = new TraceIds();
        List<DimLine> perimeterLines = DimensionRunProfile.Time(
            "Периметр",
            () => BuildPerimeter(view, collected, hosts, thickWalls, traceIds).ToList());
        if (perimeterLines.Count == 0)
        {
            return Failure("Не найден наружный периметр.");
        }

        // Кэш заполняет 08 Грани стен. Счёт встречных, дубли и размер читают его; пропуск шага читает грань при первом запросе.
        using var geometry = new PlanLineDimensioner.GeometryCache(run.CutZ);
        (List<DimLine> roomLines, perimeterLines) = DimensionRunProfile.Time(
            "Обработка линий помещений",
            () => RoomBoundaryPipeline.Build(view, hosts, algorithm, perimeterLines, geometry, thickWalls, traceIds, run));
        var prepared = new Dictionary<int, PreparedDimensionReferences>();
        (roomLines, perimeterLines) = DimensionRunProfile.Time(
            "Дубли граней",
            () => ApplyDuplicateLineFilter(view, roomLines, perimeterLines, geometry, hosts, run, prepared));
        // Скоринг считал тела последним: сброс до транзакций, свежие хендлы — по запросу.
        hosts.DropSolids();
        if (!TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
            {
                DimLineJournal.Draw(doc, view, roomLines, traceIds, run);
                DimStyleToggle.ShowLayers(doc, view, algorithm);
            }))
        {
            return Failure("Не удалось зафиксировать линии этапов.");
        }

        LabelViewApplyResult layoutResult = LabelApply.Summarize([], abortTransaction: false);
        List<(DimLine Source, Dimension Dimension)> created = [];
        Dictionary<ElementId, List<LabelFact>> labels = [];
        int textContourLineCount = 0;

        if (TransactionHelper.TryTransactionGroup(doc, "AUTODIM", () =>
            {
                DimensionTextLayoutSession layout = DimensionRunProfile.Time(
                    "Создание размеров",
                    () => TransactionHelper.CreateTransaction(doc, "Create Dimensions", () =>
                    {
                        DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), shown: true);
                        _ = TextShiftHelper.TryEnableTypeLeader(run.HorizontalType);
                        _ = TextShiftHelper.TryEnableTypeLeader(run.VerticalType);

                        var session = new DimensionTextLayoutSession(
                            view.Scale,
                            hosts,
                            lockedOutlines,
                            logLayoutDetail: DimLineJournal.IsDebugEnabled(DimStep.Dimensions));
                        created = DimensionRunProfile.Time(
                            "Размерные цепочки",
                            () => DimensionPlacement.CreateDimensionsInOrder(view, session, perimeterLines, roomLines, prepared, run));
                        DimensionRunProfile.Time("Чтение размерного текста", session.Snapshot);
                        return session;
                    }));

                LabelLayoutResult solved = DimensionRunProfile.Time("Поиск позиций текста", layout.Solve);
                labels = algorithm.AnalysisEnabled ? layout.LabelFacts(solved) : [];
                layoutResult = DimensionRunProfile.Time(
                    "Применение позиций текста",
                    () => TransactionHelper.CreateTransaction(doc, "Apply Dimension Text", () =>
                    {
                        LabelViewApplyResult applied = layout.Apply(solved);
                        if (algorithm.DebugEnabled[DimStep.Text])
                        {
                            DebugLineHelper.PlanDebugLineAppearance text = DimLineJournal.StageAppearance(view, DimLineStyles.Text);
                            textContourLineCount = layout.DrawTextContours(view, text);
                        }

                        return applied;
                    }));
                return !layoutResult.AbortTransaction;
            }))
        {
            if (textContourLineCount > 0)
            {
                DimLineJournal.Note(DimLineStyles.Text, "Созданы линии контуров эталона: " + textContourLineCount + ".");
            }

            _ = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
                DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), algorithm.Shown[DimStep.Dimensions]));
            if (algorithm.AnalysisEnabled)
            {
                DimensionRunProfile.Time("Анализ размеров", () => DimensionAnalysisCollector.Write(view, created, labels, run.CutZ));
            }

            return ToDimensionResult(layoutResult);
        }

        const string failure = "Не удалось зафиксировать транзакцию размеров.";
        // Сбой записи текста уже записан в Apply; повторную Error не создаём.
        return layoutResult.AbortTransaction ? new DimensionResult(false, failure) : Failure(failure);
    }

    private static DimensionResult Failure(string message, Exception? exception = null)
    {
        _logger.LogError(exception, "{Reason}", message);
        return new DimensionResult(false, message);
    }

    // Finder → Contour (сдвиг на наружную грань + замыкание углов + Id по Outline) → Offset;
    // floodGrid не выходит наружу, но нужен обоим шагам для знака «наружу».
    private static IReadOnlyList<DimLine> BuildPerimeter(
        View view,
        IList<Element> collected,
        PlanHostSnapshot hosts,
        IReadOnlyList<PlanWallAxes.Axis> thickWalls,
        TraceIds traceIds)
    {
        (IReadOnlyList<ElementId>? elementIds, IReadOnlyList<GeometryUtils.WallContourSourceSegment>? rawWallSegments, IReadOnlyList<GeometryUtils.WallContourSourceSegment>? columnAxisSegments, GridFloodFill? floodGrid) = PerimeterElementFinder.FindPerimeterElements(collected, hosts.CutElevation);
        if (floodGrid is not null)
        {
            DimensionRunProfile.Note("Сетка: " + floodGrid.Cols + "×" + floodGrid.Rows + " ячеек");
        }

        if (elementIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<DimLine> contour = PerimeterContour.Build(rawWallSegments, columnAxisSegments, view, hosts, floodGrid, traceIds);
        DimLineJournal.Snap(DimLineStyles.Contour, rooms: null, contour);
        double offsetFt = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        IReadOnlyList<DimLine> offset = [.. contour.Select(line =>
        {
            DimLine known = line.WithWallAxis(thickWalls);
            double next = known.PerpOffset + offsetFt;
            return PlanWallAxes.WithinWallAxes(known.WallAxes ?? [], next)
                ? known with { PerpOffset = next }
                : known;
        })];
        DimLineJournal.Snap(DimLineStyles.Perim, rooms: null, offset);
        return offset;
    }

    internal static List<DimensionType> CollectLinearDimensionTypes(Document doc)
        => DimensionHelper.GetLinearDimensionTypes(doc)
            .Where(type => type.Name != "Стиль линейных размеров")
            .OrderBy(type => type.Name, NaturalStringComparer.Instance)
            .ToList();

    private static DimensionResult ToDimensionResult(LabelViewApplyResult layout)
        => new(layout.Succeeded || layout.Partial, layout.Message);
}
