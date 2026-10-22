using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using GeometryUtils;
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
        LogManager.MinimumLevel = algorithm.AnyDebugEnabled ? LogLevel.Debug : LogLevel.Information;
        _logger.LogInformation("{Settings}", algorithm.Summary());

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
        DimensionReferenceSelection.Batch selection = DimensionReferenceSelection.Select(inputs, rooms.Count, filterEnabled);
        lines = [.. selection.Lines.Select(static item => item.Line)];
        for (int i = 0; i < lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = selection.Lines[i];
            CollectedReferences item = collected[i];
            DimensionReferenceSelection.Decision reference = decision.References;
            List<PlanLineDimensioner.PickedFace> selected = [.. reference.Selected.Faces.Select(index => item.Faces[index].Face)];
            prepared[decision.Line.TraceId] = new PreparedDimensionReferences(selected, decision.Miss, reference.Selected.UsesParallelFallback);
            if (decision.References.ExcludedFaces.Length > 0)
            {
                DimLineJournal.Note(DimLineStyles.DupRef, "#" + lines[i].TraceId + " crossing: исключено кандидатов граней " + decision.References.ExcludedFaces.Length);
            }

            if (filterEnabled && decision.Removal is DuplicateLineFilter.Removal removal)
            {
                NoteDuplicateRemoval(lines, i, removal);
            }
        }

        List<DimLine> markedRooms = [.. selection.Lines.Take(rooms.Count).Select(static item => item.Line)];
        List<DimLine> markedPerimeter = [.. selection.Lines.Skip(rooms.Count).Select(static item => item.Line)];
        DimLineJournal.Snap(DimLineStyles.DupRef, markedRooms, markedPerimeter);
        return (selection.Rooms, selection.Perimeter);
    }

    private sealed record CollectedReferences(
        DimensionReferenceSelection.Input Input,
        List<PlanLineDimensioner.FaceCandidate> Faces);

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
            var faces = new DimensionReferenceSelection.Face[all.Count];
            for (int index = 0; index < all.Count; index++)
            {
                PlanLineDimensioner.FaceCandidate face = all[index];
                string key = cache.StableKey(face.Face.Reference, view.Document);
                all[index] = face with { Face = face.Face with { StableKey = key } };
                bool crosses = crossingIds.Contains(face.Face.HostId);
                XYZ center = VectorHelper.CalculateCentroid(face.Face.Corners);
                faces[index] = new DimensionReferenceSelection.Face(key, face.RawId, face.Pick, crosses)
                {
                    AlongMm = UnitManager.FootToMm((center - segment!.GetEndPoint(0)).DotProduct(segment.Direction)),
                };
            }
            var input = new DimensionReferenceSelection.Input(line, bound, faces) { Miss = miss };
            collected[i] = new CollectedReferences(input, all);
        }

        return collected;
    }

    private static void NoteDuplicateRemoval(DimLine[] lines, int index, DuplicateLineFilter.Removal removal)
    {
        if (!DimLineJournal.IsDebugEnabled(DimStep.DupRef))
        {
            return;
        }

        string reason = removal.Similar ? "похожая линия, все грани у победителя"
            : removal.SameFaces ? "одинаковые грани, меньший общий счёт" : "меньше граней, покрытых частями нескольких линий";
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
        using PlanHostSnapshot snapshot = hosts;
        IList<Element> collected = DimensionRunProfile.Time(
            "Сбор элементов вида",
            () => ViewHelper.CollectVisibleElements(doc, view, _collectCategories));
        List<PlanWallAxes.Axis> thickWalls = RoomHoleTargetCollector.CollectThickWallAxes(view, run.CutZ);
        var traceIds = new TraceIds();
        List<DimLine> perimeterLines = DimensionRunProfile.Time(
            "Периметр",
            () => BuildPerimeter(view, collected, hosts, thickWalls, traceIds).ToList());
        if (perimeterLines.Count == 0)
        {
            return Failure("Не найден наружный периметр.");
        }

        string failure = "Не удалось зафиксировать транзакцию размеров.";
        LabelViewApplyResult textResult = LabelApply.Summarize([], abortTransaction: false);
        List<(DimLine Source, Dimension Dimension)> created = [];
        Dictionary<ElementId, List<LabelFact>> labels = [];
        LabelQuad[] forecast = [];
        int textContourLineCount = 0;

        int foreign = ExistingLinearDimensionPolicy.CountForeign(view);
        if (foreign > 0 && !ConfirmDeleteForeign(foreign))
        {
            return Failure($"Отменено: на виде {foreign} линейных размеров не от AUTODIM.");
        }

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
                IReadOnlyDictionary<long, string> gridNotes;
                using (var geometry = new PlanLineDimensioner.GeometryCache(run.CutZ))
                {
                    gridNotes = geometry.GridNotes;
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
                hosts.DropSolids();
                var session = new DimensionTextLayoutSession(
                    view.Scale,
                    hosts,
                    lockedOutlines,
                    logLayoutDetail: DimLineJournal.IsDebugEnabled(DimStep.Dimensions),
                    verifyRooms: algorithm.AnalysisEnabled);
                (PlanKey Key, int Labels, ChainFact[] R0Chains, ConflictReport Conflicts)? planForecast = null;
                if (algorithm.IsEnabled(DimStep.Planning))
                {
                    (roomLines, perimeterLines, PlanKey forecastKey, int forecastLabels, ChainFact[] r0, ConflictReport forecastConflicts) = DimensionRunProfile.Time(
                        DimensionSettingsCatalog.Title(DimStep.Planning),
                        () => DimensionPlan.Run(doc, session, perimeterLines, roomLines, prepared, run));
                    planForecast = (forecastKey, forecastLabels, r0, forecastConflicts);
                    DimLineJournal.Snap(DimLineStyles.Planning, roomLines, perimeterLines);
                }

                if (!TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
                    {
                        DimLineJournal.Draw(doc, view, roomLines, traceIds, run);
                        DimStyleToggle.ShowLayers(doc, view, algorithm);
                    }))
                {
                    failure = "Не удалось зафиксировать линии этапов.";
                    return false;
                }

                DimensionTextLayoutSession textLayout = DimensionRunProfile.Time(
                    "Создание размеров",
                    () => TransactionHelper.CreateTransaction(doc, "Create Dimensions", () =>
                    {
                        DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), shown: true);
                        _ = TextShiftHelper.TryEnableTypeLeader(run.HorizontalType);
                        _ = TextShiftHelper.TryEnableTypeLeader(run.VerticalType);

                        DimensionPlacementResult placement = DimensionRunProfile.Time(
                            "Размерные цепочки",
                            () => DimensionPlacement.CreateDimensionsInOrder(view, session, perimeterLines, roomLines, prepared, run));
                        created = placement.Created;
                        LogGrids(placement.Grids, gridNotes, placement.GridRetries);
                        roomLines = [.. placement.Lines.Where(static line => !line.IsPerimeter)];
                        perimeterLines = [.. placement.Lines.Where(static line => line.IsPerimeter)];
                        DimLineJournal.Snap(DimLineStyles.Text, roomLines, perimeterLines);
                        DimLineJournal.Draw(doc, view, [], traceIds, run);
                        DimStyleToggle.ShowLayers(doc, view, algorithm);
                        DimensionRunProfile.Time("Чтение размерного текста", session.Snapshot);
                        return session;
                    }));

                LabelLayoutResult solved = DimensionRunProfile.Time("Поиск позиций текста", textLayout.Solve);
                if (planForecast is (PlanKey expected, int expectedLabels, ChainFact[] r0Chains, ConflictReport expectedConflicts))
                {
                    HashSet<PlanMeasure> r0Expected = PlanCoverage.Measures(r0Chains);
                    ChainFact[] landed = [.. textLayout.Landed];
                    PlanMeasure[] lost = PlanCoverage.Lost(r0Expected, PlanCoverage.Measures(landed));
                    ConflictReport factConflicts = textLayout.Conflicts(solved);
                    _logger.LogInformation(
                        "План размещения, сверка: прогноз U {ForecastU}, C {ForecastC}, подписей {ForecastLabels}, R0 {ForecastR0}; факт U {FactU}, C {FactC}, подписей {FactLabels}, R0 {FactR0}{Regress}.",
                        expected.U, expected.C, expectedLabels, expected.H, solved.UnresolvedCount, factConflicts.Pairs.Length, solved.Placements.Length, r0Expected.Count - lost.Length,
                        solved.UnresolvedCount != expected.U || solved.Placements.Length != expectedLabels || lost.Length > 0 ? " — расхождение (plan-regress)" : string.Empty);
                    if (lost.Length > 0)
                    {
                        _logger.LogWarning(
                            "План размещения: после NewDimension потеряно R0 {Lost} из {Total}:{Measures}",
                            lost.Length, r0Expected.Count, string.Concat(lost.Take(10).Select(measure => Environment.NewLine + PlanCoverage.Explain(measure, r0Chains, landed))));
                    }

                    (string[] onlyForecast, string[] onlyFact) = LabelGeometry.ConflictDiff(expectedConflicts.Pairs, factConflicts.Pairs);
                    if (onlyForecast.Length + onlyFact.Length > 0)
                    {
                        _logger.LogInformation(
                            "План размещения, C: только в прогнозе {OnlyForecast} — {ForecastPairs}; только в факте {OnlyFact} — {FactPairs}.",
                            onlyForecast.Length, string.Join(", ", onlyForecast.Take(10)), onlyFact.Length, string.Join(", ", onlyFact.Take(10)));
                        string[] names = [.. onlyForecast.Concat(onlyFact).SelectMany(static pair => pair.Split('×')).Where(static name => name != "препятствие").Distinct().OrderBy(static name => name, StringComparer.Ordinal).Take(12)];
                        _logger.LogInformation(
                            "План размещения, C, подписи (вдоль/поперёк от середины сегмента, мм):{Labels}",
                            string.Concat(names.Select(name => Environment.NewLine + name + ": прогноз " + (expectedConflicts.Labels.TryGetValue(name, out string? planned) ? planned : "нет")
                                + "; факт " + (factConflicts.Labels.TryGetValue(name, out string? actual) ? actual : "нет"))));
                    }

                    string[] counts = LabelGeometry.ChainCountDiff(expectedConflicts.Names, factConflicts.Names);
                    if (counts.Length > 0)
                    {
                        _logger.LogInformation("План размещения, подписей по цепочкам (прогноз→факт): {Counts}.", string.Join(", ", counts));
                    }

                    (int inputDiffs, string[] inputLines) = LabelGeometry.InputDiff(expectedConflicts, factConflicts, max: 20);
                    if (inputDiffs > 0)
                    {
                        _logger.LogInformation(
                            "План размещения, входы раскладки прогноз/факт различаются у {Count} подписей (первые по порядку прогноза):{Labels}",
                            inputDiffs, string.Concat(inputLines.Select(static line => Environment.NewLine + line)));
                    }

                    (int placementDiffs, string[] placementLines) = LabelGeometry.PlacementDiff(expectedConflicts, factConflicts, max: 10);
                    if (placementDiffs > 0)
                    {
                        _logger.LogInformation(
                            "План размещения, позиции прогноз/факт различаются у {Count} подписей (первые по порядку прогноза):{Labels}",
                            placementDiffs, string.Concat(placementLines.Select(static line => Environment.NewLine + line)));
                    }

                    string[] onlyPlanned = LabelGeometry.PlacedOnlyInForecast(expectedConflicts, factConflicts);
                    if (onlyPlanned.Length > 0)
                    {
                        _logger.LogInformation(
                            "План размещения, подпись размещена только в прогнозе — что в факте пересекает её прогнозную рамку:{Labels}",
                            string.Concat(onlyPlanned.Select(static line => Environment.NewLine + line)));
                    }
                }
                if (algorithm.AnalysisEnabled)
                {
                    DimensionRunProfile.Time("Раскладка по полосам (замер)", textLayout.MeasureBands);
                    DimensionRunProfile.Time("Сверка помещений", textLayout.VerifyRooms);
                }

                if (algorithm.DebugEnabled[DimStep.Analysis])
                {
                    forecast = textLayout.Forecast(solved);
                }

                textResult = DimensionRunProfile.Time(
                    "Применение позиций текста",
                    () => TransactionHelper.CreateTransaction(doc, "Apply Dimension Text", () =>
                    {
                        LabelViewApplyResult applied = textLayout.Apply(solved);
                        if (planForecast is (PlanKey planned, _, _, _))
                        {
                            (int confirmedU, int confirmedC, int unread) = textLayout.Confirmed(solved, applied);
                            _logger.LogInformation(
                                "План размещения, после Apply: прогноз U {ForecastU}, C {ForecastC}; подтверждено по прочитанным позициям U {ConfirmedU}, C {ConfirmedC}, не прочитано {Unread}{Abort}{Regress}.",
                                planned.U, planned.C, confirmedU, confirmedC, unread,
                                applied.AbortTransaction ? ", Apply отменён" : string.Empty,
                                confirmedU > planned.U || confirmedC > planned.C ? " — хуже прогноза (plan-regress)" : string.Empty);
                        }
                        if (algorithm.DebugEnabled[DimStep.Text])
                        {
                            DebugLineHelper.PlanDebugLineAppearance text = DimLineJournal.StageAppearance(view, DimLineStyles.Text);
                            textContourLineCount = textLayout.DrawTextContours(view, text);
                        }

                        if (algorithm.AnalysisEnabled)
                        {
                            labels = textLayout.LabelFacts(solved, applied);
                        }

                        return applied;
                    }));
                return !textResult.AbortTransaction;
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
                    view, new DimensionAnalysisCollector.RunData(created, labels, forecast, run.CutZ,
                        algorithm.DebugEnabled[DimStep.Analysis], algorithm.Shown[DimStep.Analysis])));
            }

            return ToDimensionResult(textResult);
        }

        return textResult.AbortTransaction ? new DimensionResult(false, failure) : Failure(failure);
    }

    private static void LogGrids(IReadOnlyDictionary<long, (int Requested, int Accepted)> grids, IReadOnlyDictionary<long, string> notes, (int Tried, int Helped) retries)
    {
        if (retries.Tried > 0)
        {
            _logger.LogWarning("Оси: повтор размера со ссылкой элемента оси — цепочек {Tried}, помогло {Helped}.", retries.Tried, retries.Helped);
        }

        int requested = grids.Values.Sum(static count => count.Requested);
        int accepted = grids.Values.Sum(static count => count.Accepted);
        string lines = string.Concat(grids.Select(pair => Environment.NewLine + pair.Key + " " + pair.Value.Accepted + "/" + pair.Value.Requested
            + (notes.TryGetValue(pair.Key, out string? note) ? " " + note : string.Empty)));
        _logger.Log(accepted < requested ? LogLevel.Warning : LogLevel.Information, "Оси в размерах: принято ссылок {Accepted} из {Requested}:{Grids}", accepted, requested, lines);
    }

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
            MainContent = "Размеры вида (на зависимом виде — в его рамке), кроме заблокированных и по осям, будут заменены новыми. Отменить можно через Undo.",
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

    private static DimensionResult ToDimensionResult(LabelViewApplyResult applied)
        => new(applied.Succeeded || applied.Partial, applied.Message);
}
