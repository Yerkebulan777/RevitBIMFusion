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
        Dictionary<int, PreparedDimensionReferences> prepared,
        bool filterEnabled)
    {
        DimLine[] lines = [.. rooms, .. perimeter];
        CollectedReferences[] collected = CollectDuplicateCandidates(view, lines, cache, hosts, run);
        DimensionReferenceSelection.Input[] inputs = [.. collected.Select(static item => item.Input)];
        DimensionReferenceSelection.LineDecision[] decisions = DimensionReferenceSelection.Evaluate(inputs);
        var marked = new DimLine[lines.Length];
        var keptRooms = new List<DimLine>();
        var keptPerimeter = new List<DimLine>();
        for (int i = 0; i < lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = decisions[i];
            CollectedReferences item = collected[i];
            DimensionReferenceSelection.Decision reference = decision.References;
            var miss = item.Miss.Where(pair => reference.Selected.Ids.Contains(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
            List<PlanLineDimensioner.PickedFace> selected = PlanLineDimensioner.ResolveReferences(item.Faces, reference.Selected.Faces, reference.Dropped, miss);
            prepared[lines[i].TraceId] = new PreparedDimensionReferences(selected, miss, reference.Selected.UsesParallelFallback);
            marked[i] = lines[i] with
            {
                DuplicateFaces = decision.DuplicateFaces,
                ReferenceFaceCount = decision.ReferenceFaceCount,
                DuplicateWith = decision.DuplicateWith,
                CrossingFaceReferences = decision.References.CrossingFaces,
                CornerFaceReferences = decision.References.CornerFaces,
            };
            if (decision.References.ExcludedFaces.Length > 0)
            {
                DimLineJournal.Note(DimLineStyles.DupRef, "#" + lines[i].TraceId + " crossing: исключено кандидатов граней " + decision.References.ExcludedFaces.Length);
            }

            // Подготовленные грани нужны созданию размеров и при выключенном отборе линий.
            if (filterEnabled && decision.Removal is DuplicateLineFilter.Removal removal)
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
        DimensionReferenceSelection.Input Input,
        List<PlanLineDimensioner.FaceCandidate> Faces,
        Dictionary<long, string> Miss);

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
            DimensionReferenceSelection.Face[] faces = [.. all.Select(face =>
            {
                string key = face.Face.Reference.ConvertToStableRepresentation(view.Document);
                bool crosses = crossingIds.Contains(face.Face.HostId);
                return new DimensionReferenceSelection.Face(key, face.RawId, face.Pick, crosses);
            })];
            var input = new DimensionReferenceSelection.Input(line, bound, faces);
            collected[i] = new CollectedReferences(input, all, miss);
        }

        return collected;
    }

    private static void NoteDuplicateRemoval(DimLine[] lines, int index, DuplicateLineFilter.Removal removal)
    {
        if (!DimLineJournal.IsDebugEnabled(DimStep.DupRef))
        {
            return;
        }

        string reason = removal.SameFaces ? "одинаковые грани, меньший общий счёт" : "меньше граней, покрытых частями нескольких линий";
        string total = lines[index].Score!.Value.Total.ToString("G17", CultureInfo.InvariantCulture);
        string covering = string.Join("; ", removal.CoveringLines.Select(CoveringLine));
        DimLineJournal.Note(DimLineStyles.DupRef, "#" + lines[index].TraceId + " remove: " + reason + " L=" + total + "; " + covering);

        string CoveringLine(int other)
        {
            string score = lines[other].Score!.Value.Total.ToString("G17", CultureInfo.InvariantCulture);
            return "#" + lines[other].TraceId + " L=" + score;
        }
    }

    private static DimensionResult ExecuteFull(ViewPlan view, DimensionAlgorithmSettings algorithm, PlanViewRun run)
    {
        Document doc = view.Document;
        PlanHostSnapshot hosts = DimensionRunProfile.Time(
            "Геометрия плана",
            () => PlanHostSnapshot.Collect(view, run.CutZ));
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

        string failure = "Не удалось зафиксировать транзакцию размеров.";
        LabelViewApplyResult layoutResult = LabelApply.Summarize([], abortTransaction: false);
        List<(DimLine Source, Dimension Dimension)> created = [];
        Dictionary<ElementId, List<LabelFact>> labels = [];
        int textContourLineCount = 0;

        int foreign = ExistingLinearDimensionPolicy.CountForeign(view);
        if (foreign > 0 && !ConfirmDeleteForeign(foreign))
        {
            return Failure($"Отменено: на виде {foreign} линейных размеров не от AUTODIM.");
        }

        // После проверки периметра любой сбой группы возвращает размеры и отладочные линии прошлого прогона.
        if (TransactionHelper.TryTransactionGroup(doc, "AUTODIM", () =>
            {
                List<TextOutline> lockedOutlines = DimensionRunProfile.Time(
                    "Удаление прошлых авторазмеров",
                    () => TransactionHelper.CreateTransaction(
                        doc,
                        "Delete Previous AUTODIM",
                        () =>
                        {
                            DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: DimLineStyles.Previous);
                            return ExistingLinearDimensionPolicy.Apply(view, run.CutZ);
                        }));

                List<DimLine> roomLines;
                var prepared = new Dictionary<int, PreparedDimensionReferences>();
                // После отбора остаются только выбранные привязки; полный кэш не нужен размерам и тексту.
                using (var geometry = new PlanLineDimensioner.GeometryCache(run.CutZ))
                {
                    foreach (DimStepState step in algorithm.StepsOf(StageGroup.Preparation))
                    {
                        if (step.Enabled)
                        {
                            DimensionRunProfile.Time(DimensionSettingsCatalog.Title(step.Step), () => geometry.LoadWalls(doc, hosts));
                            DimLineJournal.Snap(DimLineStyles.Faces, rooms: null, perimeterLines);
                        }
                    }

                    (roomLines, perimeterLines) = DimensionRunProfile.Time(
                        "Обработка линий помещений",
                        () => RoomBoundaryPipeline.Build(view, hosts, algorithm, perimeterLines, geometry, thickWalls, traceIds, run));
                    (roomLines, perimeterLines) = DimensionRunProfile.Time(
                        DimensionSettingsCatalog.Title(DimStep.DupRef),
                        () => ApplyDuplicateLineFilter(view, roomLines, perimeterLines, geometry, hosts, run, prepared, algorithm.LineSelectionEnabled));
                }
                LogLinesFingerprint(roomLines, perimeterLines);
                // Скоринг считал тела последним: сброс до транзакций, свежие хендлы — по запросу.
                hosts.DropSolids();
                if (!TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
                    {
                        DimLineJournal.Draw(doc, view, roomLines, traceIds, run);
                        DimStyleToggle.ShowLayers(doc, view, algorithm);
                    }))
                {
                    failure = "Не удалось зафиксировать линии этапов.";
                    return false;
                }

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
                        DimensionPlacementResult placement = DimensionRunProfile.Time(
                            "Размерные цепочки",
                            () => DimensionPlacement.CreateDimensionsInOrder(view, session, perimeterLines, roomLines, prepared, run));
                        created = placement.Created;
                        roomLines = [.. placement.Lines.Where(static line => !line.IsPerimeter)];
                        perimeterLines = [.. placement.Lines.Where(static line => line.IsPerimeter)];
                        DimLineJournal.Snap(DimLineStyles.Text, roomLines, perimeterLines);
                        DimLineJournal.Draw(doc, view, [], traceIds, run);
                        DimStyleToggle.ShowLayers(doc, view, algorithm);
                        DimensionRunProfile.Time("Чтение размерного текста", session.Snapshot);
                        return session;
                    }));

                LabelLayoutResult solved = DimensionRunProfile.Time("Поиск позиций текста", layout.Solve);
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

                        if (algorithm.AnalysisEnabled)
                        {
                            labels = layout.LabelFacts(solved, applied);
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
                DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), algorithm.DimensionsCategoryShown));
            if (algorithm.AnalysisEnabled)
            {
                DimensionRunProfile.Time("Анализ размеров", () => DimensionAnalysisCollector.Write(
                    view, new DimensionAnalysisCollector.RunData(created, labels, run.CutZ,
                        algorithm.DebugEnabled[DimStep.Analysis], algorithm.Shown[DimStep.Analysis])));
            }

            return ToDimensionResult(layoutResult);
        }

        // Сбой записи текста уже записан в Apply; повторную Error не создаём.
        return layoutResult.AbortTransaction ? new DimensionResult(false, failure) : Failure(failure);
    }

    // Информационная строка (не Debug): прогоны с разной отладкой и видимостью должны давать один отпечаток.
    // Разный отпечаток при тех же настройках алгоритма — недетерминизм конвейера линий, не слоя отладки.
    private static void LogLinesFingerprint(IReadOnlyList<DimLine> rooms, IReadOnlyList<DimLine> perimeter)
    {
        uint hash = DimLineLogText.Fingerprint(rooms.Concat(perimeter));
        _logger.LogInformation("Линии после отбора: помещения {Rooms}, периметр {Perimeter}, отпечаток {Hash:X8}.", rooms.Count, perimeter.Count, hash);
    }

    private static bool ConfirmDeleteForeign(int count)
    {
        var dialog = new Autodesk.Revit.UI.TaskDialog("AUTODIM")
        {
            MainInstruction = $"Удалить {count} линейных размеров, созданных не AUTODIM?",
            MainContent = "Размеры вида (и основного вида, если вид зависимый), кроме заблокированных и по осям, будут заменены новыми. Отменить можно через Undo.",
            CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Yes | Autodesk.Revit.UI.TaskDialogCommonButtons.No,
            DefaultButton = Autodesk.Revit.UI.TaskDialogResult.No,
        };
        return dialog.Show() == Autodesk.Revit.UI.TaskDialogResult.Yes;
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
