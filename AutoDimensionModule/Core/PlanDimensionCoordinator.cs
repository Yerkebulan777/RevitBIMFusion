using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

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

    public static DimensionResult DimensionPlanView(ViewPlan view, bool? replaceForeignDimensions = null,
        string? settingsSnapshotPath = null)
    {
        Document doc = view.Document;
        _logger.LogInformation("View {ViewId}: {ViewName}, scale 1:{Scale}.", view.Id, view.Name, view.Scale);
        List<DimensionType> dimensionTypes = CollectLinearDimensionTypes(doc);

        if (dimensionTypes.Count == 0)
        {
            return ReportFailure("No linear dimension type found.");
        }

        DimensionAlgorithmSettings algorithm = DimensionAlgorithmSettings.Load(settingsSnapshotPath ?? DimensionAlgorithmSettings.FilePath);
        if (FindSavedTypes(dimensionTypes, algorithm) is not (DimensionType horizontalType, DimensionType verticalType))
        {
            return ReportFailure("Choose dimension types: AUTODIM > Settings.");
        }

        var run = new PlanViewRun(
            LevelHelper.GetCutPlaneElevation(view),
            horizontalType,
            verticalType,
            doc.Application.ShortCurveTolerance);
        algorithm.ApplyThresholdValues();
        LogManager.MinimumLevel = algorithm.AnyDebugEnabled ? LogLevel.Debug : LogLevel.Information;
        _logger.LogInformation("{Settings}", algorithm.DescribeSettings());

        try
        {
            DimensionRunProfile.Reset();
            DimLineJournal.Reset(algorithm.DebugEnabled);
            GeometryHelper.ClearRoomPolygonCache();
            return RunDimensioningPipeline(view, algorithm, run, replaceForeignDimensions);
        }
        catch (InvalidOperationException ex)
        {
            return ReportFailure(ex.Message, ex);
        }
        finally
        {
            DimensionRunProfile.WriteSummary();
            DimLineJournal.WriteLog();
            DimLineJournal.Reset();
            GeometryHelper.ClearRoomPolygonCache();
            LogManager.MinimumLevel = LogLevel.Information;
            // Revit wrappers free native memory in finalizers; the managed heap stays small, so the GC would not run on its own.
            // shortcut: unconditional blocking gen2 GC per view (~hundreds of ms); gate on element count if it shows in profiles.
            GC.Collect(2, GCCollectionMode.Forced, blocking: true);
            GC.WaitForPendingFinalizers();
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
        bool filterEnabled,
        bool report = true)
    {
        DimLine[] lines = [.. rooms, .. perimeter];
        CollectedReferences[] collected = CollectDuplicateCandidates(view, lines, cache, hosts, run);
        DimensionReferenceSelection.Input[] inputs = [.. collected.Select(static item => item.Input)];
        DimensionReferenceSelection.Batch selection = DimensionReferenceSelection.SelectLinesAndReferences(inputs, rooms.Count, filterEnabled);
        lines = [.. selection.Lines.Select(static item => item.Line)];
        for (int i = 0; i < lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = selection.Lines[i];
            CollectedReferences item = collected[i];
            DimensionReferenceSelection.Decision reference = decision.References;
            List<PlanLineDimensioner.PickedFace> selected = [.. reference.Selected.Faces.Select(index => item.Faces[index].Face)];
            prepared[decision.Line.TraceId] = new PreparedDimensionReferences(selected, decision.Miss);
            if (report && decision.References.ExcludedFaces.Length > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + lines[i].TraceId + " crossing: excluded face candidates " + decision.References.ExcludedFaces.Length);
            }

            if (filterEnabled && decision.Removal is DuplicateLineFilter.Removal removal)
            {
                LogDuplicateRemoval(lines, i, removal);
            }
        }

        if (report)
        {
            DimLineJournal.CaptureSnapshot(DimLineStyles.DupRef, selection.Rooms, selection.Perimeter);
        }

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
            using Line? segment = run.CreateLine(line);
            var miss = new Dictionary<long, string>();
            List<PlanLineDimensioner.FaceCandidate> all = segment is null
                ? []
                : PlanLineDimensioner.CollectCandidates(view, segment, [.. bound], cache, miss);
            HashSet<long> crossingIds = segment is null ? [] : hosts.CollectCrossingHostIds(segment);
            var faces = new DimensionReferenceSelection.Face[all.Count];
            for (int index = 0; index < all.Count; index++)
            {
                PlanLineDimensioner.FaceCandidate face = all[index];
                string key = cache.GetStableReferenceKey(face.Face.Reference, view.Document);
                all[index] = face with { Face = face.Face with { StableKey = key } };
                bool crosses = crossingIds.Contains(face.Face.HostId);
                XYZ center = VectorHelper.CalculateCentroid(face.Face.Corners);
                faces[index] = new DimensionReferenceSelection.Face(key, face.RawId, face.Pick, crosses)
                {
                    AlongMm = UnitManager.FootToMm((center - segment!.GetEndPoint(0)).DotProduct(segment.Direction)),
                    Host = face.Face.Host,
                };
            }
            var input = new DimensionReferenceSelection.Input(line, bound, faces) { Miss = miss };
            collected[i] = new CollectedReferences(input, all);
        }

        return collected;
    }

    private static void LogDuplicateRemoval(DimLine[] lines, int index, DuplicateLineFilter.Removal removal)
    {
        if (!DimLineJournal.IsDebugEnabled(DimStep.DupRef))
        {
            return;
        }

        string reason = removal.Similar ? "similar line, winner has all faces"
            : removal.SameFaces ? "same faces, lower total score" : "fewer faces covered by parts of several lines";
        string total = DimLineScore.FormatValue(lines[index].Score!.Value.Total);
        string covering = string.Join("; ", removal.CoveringLines.Select(DescribeCoveringLine));
        DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + lines[index].TraceId + " remove: " + reason + " L=" + total + "; " + covering);

        string DescribeCoveringLine(int other)
        {
            string score = DimLineScore.FormatValue(lines[other].Score!.Value.Total);
            return "#" + lines[other].TraceId + " L=" + score;
        }
    }

    private static DimensionResult RunDimensioningPipeline(ViewPlan view, DimensionAlgorithmSettings algorithm, PlanViewRun run,
        bool? replaceForeignDimensions)
    {
        if (!algorithm.PerimeterEnabled && !algorithm.RoomsEnabled)
        {
            return new DimensionResult(true, "Группы периметра и помещений отключены; существующие размеры сохранены.") { IsComplete = false };
        }

        DimensionReferencePairs? existingPairs = null;
        int existingCount = 0;
        if (algorithm.DimensionsEnabled && !algorithm.ReplaceExistingDimensions)
        {
            if (!ExistingLinearDimensionPolicy.TryCollectReferencePairs(view, out DimensionReferencePairs pairs, out existingCount))
            {
                return new DimensionResult(true, "Не удалось прочитать привязки существующих размеров; новые размеры не созданы.") { IsComplete = false };
            }

            existingPairs = pairs;
        }

        Document doc = view.Document;
        PlanHostSnapshot hosts = DimensionRunProfile.MeasureDuration(
            "Plan geometry",
            () => PlanHostSnapshot.CaptureVisibleHosts(view, run.CutZ));
        using PlanHostSnapshot snapshot = hosts;
        IList<Element> collected = algorithm.PerimeterEnabled
            ? DimensionRunProfile.MeasureDuration("View elements", () => ViewHelper.CollectVisibleElements(doc, view, _collectCategories))
            : [];
        List<PlanWallAxes.Axis> thickWalls = RoomHoleTargetCollector.CollectThickWallAxes(view, run.CutZ);
        var traceIds = new TraceIds();
        DimLineJournal.SetTraceIds(traceIds);
        List<DimLine> perimeterLines = algorithm.PerimeterEnabled
            ? DimensionRunProfile.MeasureDuration("Perimeter", () => BuildPerimeter(view, collected, hosts, thickWalls, traceIds).ToList())
            : [];
        if (algorithm.PerimeterEnabled && perimeterLines.Count == 0)
        {
            return ReportFailure("No outer perimeter found.");
        }

        string failure = "Could not commit the dimension transaction.";
        LabelViewApplyResult textResult = LabelApply.SummarizeResults([], abortTransaction: false);
        int textContourLineCount = 0;
        int createdDimensions = 0;
        bool dimensionsComplete = true;
        bool textCaptured = false;
        DimensionResult? completedResult = null;
        bool noLines = false;
        bool noDimensions = false;
        int skippedExisting = 0;
        ChainFact[] expectedMeasurements = [];

        int foreign = algorithm.ReplaceExistingDimensions ? ExistingLinearDimensionPolicy.CountReplaceableForeignDimensions(view) : 0;
        if (foreign > 0 && !(replaceForeignDimensions ?? ConfirmForeignDimensionDeletion(foreign)))
        {
            return ReportFailure($"Cancelled: {foreign} linear dimensions on the view are not from AUTODIM.");
        }

        if (TransactionHelper.TryTransactionGroup(doc, "AUTODIM", () =>
            {
                List<TextOutline> lockedOutlines = DimensionRunProfile.MeasureDuration(
                    "Delete previous AUTODIM",
                    () => TransactionHelper.CreateTransaction(
                        doc,
                        "Delete Previous AUTODIM",
                        () =>
                        {
                            DebugLineHelper.RemovePreviousDebugLines(doc, view, extraStyleNames: DimLineStyles.Previous);
                            return algorithm.ReplaceExistingDimensions
                                ? ExistingLinearDimensionPolicy.DeleteReplaceableDimensions(view, run.CutZ)
                                : algorithm.DimensionsEnabled ? ExistingLinearDimensionPolicy.CollectExistingOutlines(view, run.CutZ) : [];
                        }));

                List<DimLine> roomLines;
                var prepared = new Dictionary<int, PreparedDimensionReferences>();
                bool CoveredByExisting(DimLine line)
                {
                    string[] references = [.. prepared[line.TraceId].Faces.Select(face =>
                        ExistingLinearDimensionPolicy.ReferenceKey(doc, face.Reference))];
                    bool covered = existingPairs!.Covers(references);
                    if (covered)
                    {
                        _logger.LogWarning("Existing dimensions: chain #{Trace} skipped, all {Count} references already measured.", line.TraceId, references.Length);
                    }

                    return covered;
                }

                IReadOnlyDictionary<long, string> gridNotes;
                var session = new DimensionTextLayoutSession(
                    view.Scale,
                    hosts,
                    lockedOutlines,
                    logLayoutDetail: DimLineJournal.IsDebugEnabled(DimStep.Creation));
                DimensionRunContext placementContext;
                List<PlanWallAxes.Axis> clearance = [];
                using (var geometry = new PlanLineDimensioner.GeometryCache(run.CutZ))
                {
                    gridNotes = geometry.GridNotes;
                    foreach (DimStepState step in algorithm.GetStepsInGroup(StageGroup.Preparation))
                    {
                        if (step.Enabled && algorithm.PerimeterEnabled)
                        {
                            DimensionRunProfile.MeasureDuration(DimensionSettingsCatalog.GetStage(step.Step).Title, () => geometry.LoadWalls(doc, hosts));
                            DimLineJournal.LogStageMessage(DimLineStyles.Faces, $"cached {geometry.WallCount} walls ({geometry.SideFaceCount} side faces, {geometry.SolidFaceCount} solid faces)");
                            DimLineJournal.CaptureSnapshot(DimLineStyles.Faces, rooms: null, perimeterLines);
                        }
                    }

                    var references = new DimensionReferenceCounter(view, geometry, hosts, run);
                    List<PlanWallAxes.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(
                        view, hosts.CutElevation, algorithm.IsEnabled(DimStep.Planning) ? run.CutZ : null, out clearance);
                    List<PlanWallAxes.Axis> dimensionAxes = ExistingLinearDimensionPolicy.CollectDimensionAxes(view);
                    var scoring = new DimLineContext(view, references, wallAxes, thickWalls, traceIds)
                    {
                        ShiftObstacles = [.. thickWalls, .. dimensionAxes],
                    };
                    placementContext = new DimensionRunContext(session, run, scoring, prepared);
                    (roomLines, perimeterLines) = DimensionRunProfile.MeasureDuration(
                        "Room lines",
                        () => RoomBoundaryPipeline.BuildDimensionLines(view, hosts, algorithm, perimeterLines, scoring,
                            (rooms, perimeter) => algorithm.LineSelectionEnabled || DimLineJournal.IsDebugEnabled(DimStep.DupRef)
                                ? DimensionRunProfile.MeasureDuration(
                                    DimensionSettingsCatalog.GetStage(DimStep.DupRef).Title,
                                    () => ApplyDuplicateLineFilter(view, rooms, perimeter, geometry, hosts, run, prepared, algorithm.LineSelectionEnabled))
                                : (rooms, perimeter)));
                    if (roomLines.Count == 0 && perimeterLines.Count == 0)
                    {
                        noLines = true;
                        return false;
                    }

                    // Merged lines are new, so their references are prepared again; removal already ran before the merge.
                    (roomLines, perimeterLines) = DimensionRunProfile.MeasureDuration(
                        "Reference faces",
                        () => ApplyDuplicateLineFilter(view, roomLines, perimeterLines, geometry, hosts, run, prepared, filterEnabled: false, report: false));
                    if (existingPairs is not null)
                    {
                        // shortcut: skip only a chain whose faces existing dimensions already join; a partly covered chain stays whole, not trimmed.
                        skippedExisting += roomLines.RemoveAll(CoveredByExisting);
                        skippedExisting += perimeterLines.RemoveAll(CoveredByExisting);
                        if (skippedExisting > 0)
                        {
                            _logger.LogWarning("Existing dimensions: skipped {Count} chains already covered.", skippedExisting);
                        }

                        if (roomLines.Count == 0 && perimeterLines.Count == 0)
                        {
                            noLines = true;
                            return false;
                        }
                    }
                    LogLinesFingerprint(roomLines, perimeterLines);
                    if (algorithm.IsEnabled(DimStep.Dimensions))
                    {
                        (roomLines, perimeterLines) = DimensionRunProfile.MeasureDuration(
                            DimensionSettingsCatalog.GetStage(DimStep.Dimensions).Title,
                            () => DimensionPlacement.RemoveDuplicateSegments(placementContext, perimeterLines, roomLines));
                    }
                    if (roomLines.Count == 0 && perimeterLines.Count == 0)
                    {
                        noLines = true;
                        return false;
                    }

                    if (algorithm.IsEnabled(DimStep.Planning))
                    {
                        clearance.AddRange(dimensionAxes);
                    }
                }
                hosts.DropSolids();
                if (algorithm.IsEnabled(DimStep.Dimensions))
                {
                    DimLineJournal.CaptureSnapshot(DimLineStyles.References, roomLines, perimeterLines);
                }
                DimensionPlacement.RemoveRowShortGridReferences(placementContext, perimeterLines, roomLines);
                PlanVerification.Creation? creationCheck = null;
                if (algorithm.IsEnabled(DimStep.Planning))
                {
                    (roomLines, perimeterLines) = DimensionRunProfile.MeasureDuration(
                        DimensionSettingsCatalog.GetStage(DimStep.Planning).Title,
                        () => DimensionPlan.OptimizeLinePositions(doc, placementContext, perimeterLines, roomLines, clearance));
                    DimLineJournal.CaptureSnapshot(DimLineStyles.Planning, roomLines, perimeterLines);
                }

                if (existingPairs is not null)
                {
                    int skippedAfterPlanning = roomLines.RemoveAll(CoveredByExisting) + perimeterLines.RemoveAll(CoveredByExisting);
                    if (skippedAfterPlanning > 0)
                    {
                        skippedExisting += skippedAfterPlanning;
                        session.ClearForecast();
                        _logger.LogWarning("Existing dimensions: skipped {Count} chains after planning.", skippedAfterPlanning);
                    }

                    if (roomLines.Count == 0 && perimeterLines.Count == 0)
                    {
                        noLines = true;
                        return false;
                    }
                }

                PlanVerification.Forecast? planForecast = session.PlanForecast;
                if (!TransactionHelper.CreateTransaction(doc, "AutoDIM lines", () =>
                    {
                        DimLineJournal.DrawLines(doc, view, roomLines, traceIds, run);
                        DimStyleToggle.ShowLayers(doc, view, algorithm);
                    }))
                {
                    failure = "Could not commit stage lines.";
                    return false;
                }

                if (!algorithm.DimensionsEnabled)
                {
                    return true;
                }

                DimensionCategoryVisibility categoryVisibility = DimensionCategoryVisibility.Capture(view, DimStyleToggle.GetDimensionsCategory(doc).Id);
                DimensionTextLayoutSession textLayout = DimensionRunProfile.MeasureDuration(
                    "Create dimensions",
                    () => TransactionHelper.CreateTransaction(doc, "Create Dimensions", () =>
                    {
                        DimStyleToggle.SetShown(view, DimStyleToggle.GetDimensionsCategory(doc), shown: true);
                        _ = TextShiftHelper.TryEnableTypeLeader(run.HorizontalType);
                        _ = TextShiftHelper.TryEnableTypeLeader(run.VerticalType);

                        DimensionPlacementResult placement = DimensionRunProfile.MeasureDuration(
                            "Dimension chains",
                            () => DimensionPlacement.CreateDimensionsInOrder(view, placementContext, perimeterLines, roomLines));
                        expectedMeasurements = planForecast?.R0Chains ?? placement.Expected;
                        dimensionsComplete = placement.Complete;
                        createdDimensions = placement.Created.Count;
                        LogGrids(placement.Grids, gridNotes, placement.GridRetries);
                        roomLines = [.. placement.Lines.Where(static line => !line.IsPerimeter)];
                        perimeterLines = [.. placement.Lines.Where(static line => line.IsPerimeter)];
                        DimLineJournal.CaptureSnapshot(DimLineStyles.Text, roomLines, perimeterLines);
                        DimLineJournal.DrawLines(doc, view, [], traceIds, run);
                        DimStyleToggle.ShowLayers(doc, view, algorithm);
                        textCaptured = DimensionRunProfile.MeasureDuration("Read dimension text", session.CaptureTextPositions);
                        return session;
                    }));

                if (createdDimensions == 0)
                {
                    noDimensions = true;
                    return false;
                }

                LabelLayoutResult solved = DimensionRunProfile.MeasureDuration("Find text positions", textLayout.CalculateTextLayout);
                ConflictReport factConflicts = textLayout.BuildConflictReport(solved);
                if (planForecast is (PlanKey expected, int expectedLabels, _, _))
                {
                    ChainFact[] landed = [.. textLayout.Landed];
                    PlanVerification.Creation comparison = PlanVerification.CompareCreation(planForecast, landed, solved, factConflicts);
                    creationCheck = comparison;
                    _logger.LogInformation(
                        "Placement check: forecast U {ForecastU}, C {ForecastC}, labels {ForecastLabels}, R0 {ForecastR0}; actual U {FactU}, C {FactC}, labels {FactLabels}, R0 {FactR0}{Regress}.",
                        expected.U, expected.C, expectedLabels, expected.H, solved.UnresolvedCount, factConflicts.Pairs.Length, solved.Placements.Length, comparison.Coverage,
                        comparison.Regressed ? " - mismatch (plan-regress)" : string.Empty);
                    if (comparison.Lost.Length > 0)
                    {
                        _logger.LogWarning(
                            "Placement: R0 lost after NewDimension {Lost} of {Total}:{Measures}",
                            comparison.Lost.Length, comparison.Total, string.Concat(comparison.LostDetails.Select(static line => Environment.NewLine + line)));
                    }

                    string[] onlyForecast = comparison.OnlyForecast, onlyFact = comparison.OnlyFact;
                    if (onlyForecast.Length + onlyFact.Length > 0)
                    {
                        _logger.LogInformation(
                            "Placement C: forecast only {OnlyForecast} - {ForecastPairs}; actual only {OnlyFact} - {FactPairs}.",
                            onlyForecast.Length, string.Join(", ", onlyForecast.Take(10)), onlyFact.Length, string.Join(", ", onlyFact.Take(10)));
                        _logger.LogInformation(
                            "Placement C, labels (along/across from segment middle, mm):{Labels}",
                            string.Concat(comparison.ConflictLabels.Select(static line => Environment.NewLine + line)));
                    }

                    string[] counts = comparison.ChainCounts;
                    if (counts.Length > 0)
                    {
                        _logger.LogInformation("Placement, labels per chain (forecast->actual): {Counts}.", string.Join(", ", counts));
                    }

                    PlanVerification.Differences inputDifferences = comparison.InputDifferences;
                    if (inputDifferences.Count > 0)
                    {
                        _logger.LogInformation(
                            "Placement, layout inputs differ forecast/actual for {Count} labels (first in forecast order):{Labels}",
                            inputDifferences.Count, string.Concat(inputDifferences.Lines.Select(static line => Environment.NewLine + line)));
                    }

                    PlanVerification.Differences placementDifferences = comparison.PlacementDifferences;
                    if (placementDifferences.Count > 0)
                    {
                        _logger.LogInformation(
                            "Placement, positions differ forecast/actual for {Count} labels (first in forecast order):{Labels}",
                            placementDifferences.Count, string.Concat(placementDifferences.Lines.Select(static line => Environment.NewLine + line)));
                    }

                    string[] onlyPlanned = comparison.OnlyPlanned;
                    if (onlyPlanned.Length > 0)
                    {
                        _logger.LogInformation(
                            "Placement, label placed only in forecast - what crosses its forecast frame in the actual layout:{Labels}",
                            string.Concat(onlyPlanned.Select(static line => Environment.NewLine + line)));
                    }
                }
                textResult = DimensionRunProfile.MeasureDuration(
                    "Apply text positions",
                    () => TransactionHelper.CreateTransaction(doc, "Apply Dimension Text", () =>
                    {
                        LabelViewApplyResult applied = textLayout.ApplyTextPositions(solved);
                        if (algorithm.DebugEnabled[DimStep.Creation])
                        {
                            DebugLineHelper.PlanDebugLineAppearance text = DimLineJournal.CreateStageAppearance(view, DimLineStyles.Text);
                            textContourLineCount = textLayout.DrawTextContours(view, text);
                        }

                        return applied;
                    }));
                if (textResult.AbortTransaction)
                {
                    failure = "Не удалось применить позиции размерного текста. Изменения вида отменены.";
                    return false;
                }

                (int confirmedU, int confirmedC, int unreadText) = textLayout.MeasureAppliedLayout(solved, textResult);
                (ChainFact[] confirmedChains, int unreadMeasurements) = textLayout.ReadAcceptedMeasurements();
                PlanVerification.Measurements measurements = DimensionRunProfile.MeasureDuration(
                    "Verify measurements", () => PlanVerification.VerifyMeasurements(expectedMeasurements, confirmedChains, unreadMeasurements, traceIds));
                int required = PlanCoverage.CollectMeasuredPairs(expectedMeasurements).Count;
                _logger.LogInformation(
                    "Quality after Apply: U {U}, C {C}, X {X}, D {D}; required {Kept}/{Required}, exact R0 lost {ExactLost}; duplicate faces {Faces}, segments {Segments}; unread measurements {Unread}, text {UnreadText}.",
                    confirmedU, confirmedC, measurements.X, measurements.D, required - measurements.Lost.Length, required, measurements.ExactLost.Length,
                    measurements.DuplicateFaces, measurements.DuplicateSegments, measurements.Unread, unreadText);
                if (measurements.MustRollback)
                {
                    string details = string.Join("; ", measurements.Lost.Select(static measure => measure.ToString()));
                    _logger.LogError("Measurements not preserved: lost {Lost}, unread {Unread}; {Measures}. Rolling back view.", measurements.Lost.Length, measurements.Unread, details);
                    failure = measurements.Unread > 0
                        ? "Не удалось подтвердить измерение. Прежние размеры восстановлены; подробности в журнале."
                        : "Потеряно нужное измерение: " + details + ". Прежние размеры восстановлены; подробности в журнале.";
                    return false;
                }

                PlanKey baseline = planForecast?.Key ?? new PlanKey(solved.UnresolvedCount, factConflicts.Pairs.Length, required, measurements.X,
                    D: FaceDuplicates.Collect(expectedMeasurements).Count == 0 ? 1 : -1);
                var appliedFact = new PlanVerification.Applied(confirmedU, confirmedC, unreadText, false);
                var completion = PlanVerification.CompleteRun(creationCheck, baseline, appliedFact, measurements,
                    new(textResult, dimensionsComplete, textCaptured, existingCount, skippedExisting));
                completedResult = completion.Result;
                if (!completion.QualityComplete)
                {
                    if (existingCount > 0)
                    {
                        _logger.LogWarning("Existing dimensions are preserved but not included in the quality audit; review the result.");
                    }
                    else
                    {
                        _logger.LogWarning("Quality needs review; required measurements are preserved. Keeping dimensions with diagnostics.");
                    }
                }

                bool visibilityCommitted = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
                    categoryVisibility.Restore());
                if (!visibilityCommitted)
                {
                    failure = "Не удалось применить видимость размеров. Изменения вида отменены.";
                    return false;
                }

                return true;
            }))
        {
            if (!algorithm.DimensionsEnabled)
            {
                return new DimensionResult(true, "Создание размеров отключено; существующие размеры сохранены.") { IsComplete = false };
            }

            if (textContourLineCount > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Text, "Reference text outline lines created: " + textContourLineCount + ".");
            }

            return completedResult!;
        }

        if (noLines)
        {
            return DimensionResult.NoLines(skippedExisting > 0);
        }

        if (noDimensions)
        {
            return DimensionResult.NoDimensions();
        }

        return ReportFailure(failure);
    }

    private static void LogGrids(IReadOnlyDictionary<long, (int Requested, int Accepted)> grids, IReadOnlyDictionary<long, string> notes, (int Tried, int Helped) retries)
    {
        if (retries.Tried > 0)
        {
            _logger.LogWarning("Grids: dimension retry with element reference - chains {Tried}, helped {Helped}.", retries.Tried, retries.Helped);
        }

        int requested = grids.Values.Sum(static count => count.Requested);
        int accepted = grids.Values.Sum(static count => count.Accepted);
        if (accepted == requested)
        {
            _logger.LogInformation("Grids in dimensions: accepted {Accepted} of {Requested} references.", accepted, requested);
            return;
        }

        string lines = string.Concat(grids.Select(pair => Environment.NewLine + pair.Key + " " + pair.Value.Accepted + "/" + pair.Value.Requested
            + (notes.TryGetValue(pair.Key, out string? note) ? " " + note : string.Empty)));
        _logger.LogWarning("Grids in dimensions: accepted {Accepted} of {Requested} references:{Grids}", accepted, requested, lines);
    }

    private static void LogLinesFingerprint(IReadOnlyList<DimLine> rooms, IReadOnlyList<DimLine> perimeter)
    {
        uint hash = DimLineLogText.CalculateFingerprint(rooms.Concat(perimeter));
        _logger.LogInformation("Lines after selection: rooms {Rooms}, perimeter {Perimeter}, fingerprint {Hash:X8}.", rooms.Count, perimeter.Count, hash);
    }

    private static bool ConfirmForeignDimensionDeletion(int count)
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

    private static DimensionResult ReportFailure(string message, Exception? exception = null)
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
            DimensionRunProfile.AddEntry("Grid: " + floodGrid.Cols + "x" + floodGrid.Rows + " cells");
        }

        if (elementIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<DimLine> contour = PerimeterContour.BuildDimensionLines(rawWallSegments, columnAxisSegments, view, hosts, floodGrid, traceIds);
        DimLineJournal.CaptureSnapshot(DimLineStyles.Contour, rooms: null, contour);
        double offsetFt = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        IReadOnlyList<DimLine> offset = [.. contour.Select(line =>
        {
            DimLine known = line.WithWallAxis(thickWalls);
            double next = known.PerpOffset + offsetFt;
            return PlanWallAxes.AreAllWallAxesWithinLimit(known.WallAxes ?? [], next)
                ? known with { PerpOffset = next }
                : known;
        })];
        DimLineJournal.LogStageMessage(DimLineStyles.Perim, $"perimeter offset: +{DimensionThresholds.PerimeterOffsetMm:0} mm");
        DimLineJournal.CaptureSnapshot(DimLineStyles.Perim, rooms: null, offset);
        return offset;
    }

    internal static List<DimensionType> CollectLinearDimensionTypes(Document doc)
        => DimensionHelper.GetLinearDimensionTypes(doc)
            .Where(type => type.Name != "Стиль линейных размеров")
            .OrderBy(type => type.Name, NaturalStringComparer.Instance)
            .ToList();

}
