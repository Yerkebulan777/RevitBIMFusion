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
            return ReportFailure("В проекте нет типов линейных размеров.", "No linear dimension type found.");
        }

        DimensionAlgorithmSettings algorithm = DimensionAlgorithmSettings.Load(settingsSnapshotPath ?? DimensionAlgorithmSettings.FilePath);
        if (FindSavedTypes(dimensionTypes, algorithm) is not (DimensionType horizontalType, DimensionType verticalType))
        {
            return ReportFailure("Выберите типы размеров в меню «Кладочный → Настройки».", "No saved linear dimension types selected.");
        }

        var run = new PlanViewRun(
            LevelHelper.GetCutPlaneElevation(view),
            horizontalType,
            verticalType,
            doc.Application.ShortCurveTolerance);
        algorithm.ApplyThresholdValues();
        LogManager.MinimumLevel = algorithm.AnyDebugEnabled ? LogLevel.Debug : LogLevel.Information;
        _logger.LogInformation("{Settings}", algorithm.DescribeSettings());
        _logger.LogInformation("{Visibility}", new DimensionCategoryVisibility(view, DimStyleToggle.GetDimensionsCategory(doc).Id).Describe());

        try
        {
            DimensionRunProfile.Reset();
            DimLineJournal.Reset(algorithm.DebugEnabled);
            GeometryHelper.ClearRoomPolygonCache();
            return RunDimensioningPipeline(view, algorithm, run, replaceForeignDimensions);
        }
        catch (InvalidOperationException ex)
        {
            return ReportFailure("Не удалось построить размеры. Подробности см. в журнале надстройки.", ex.Message, ex);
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

    private static DimensionResult RunDimensioningPipeline(ViewPlan view, DimensionAlgorithmSettings algorithm, PlanViewRun run,
        bool? replaceForeignDimensions)
    {
        var state = new DimensionRunState(view, algorithm, run, replaceForeignDimensions);
        try
        {
            if (PrepareRunInputs(state) is { } earlyResult)
            {
                return earlyResult;
            }

            if (ConfirmForeignReplacement(state) is { } declined)
            {
                return declined;
            }

            bool groupSucceeded = TransactionHelper.TryTransactionGroup(state.Doc, "AUTODIM", () =>
            {
                RunGroupPhases(state);
                return !state.Stopped;
            });

            if (groupSucceeded && algorithm.DimensionsEnabled && state.TextContourLineCount > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Text, "Reference text outline lines created: " + state.TextContourLineCount + ".");
            }

            return new RunCompletion(groupSucceeded, algorithm.DimensionsEnabled, state.Outcome, state.SkippedExisting, state.CompletedResult, state.Failure)
                .Resolve();
        }
        finally
        {
            state.Hosts?.Dispose();
        }
    }

    // Pre-group inputs: existing dimensions, wall geometry, visible elements, perimeter. A result here skips the whole group.
    private static DimensionResult? PrepareRunInputs(DimensionRunState state)
    {
        DimensionAlgorithmSettings algorithm = state.Algorithm;
        if (!algorithm.PerimeterEnabled && !algorithm.RoomsEnabled)
        {
            return new DimensionResult(true, "Группы периметра и помещений отключены; существующие размеры сохранены.") { IsComplete = false };
        }

        if (algorithm.DimensionsEnabled && !algorithm.ReplaceExistingDimensions)
        {
            if (!ExistingLinearDimensionPolicy.TryCollectReferencePairs(state.View, out DimensionReferencePairs pairs, out int existingCount))
            {
                return new DimensionResult(true, "Не удалось прочитать привязки существующих размеров; новые размеры не созданы.") { IsComplete = false };
            }

            state.ExistingPairs = pairs;
            state.ExistingCount = existingCount;
        }

        PlanViewRun run = state.Run;
        state.WallMerge = DimensionRunProfile.MeasureDuration("Wall stubs", () => RoomHoleTargetCollector.CollectWallStubMerge(state.View, run.CutZ));
        if (state.WallMerge.Removed.Count > 0)
        {
            _logger.LogInformation(
                "Short walls merged into collinear walls of the same thickness (dropped→kept): {Pairs}.",
                string.Join(", ", state.WallMerge.Removed.Select(static pair => pair.Key + "→" + pair.Value)));
        }

        state.Hosts = DimensionRunProfile.MeasureDuration("Plan geometry", () => PlanHostSnapshot.CaptureVisibleHosts(state.View, run.CutZ, merge: state.WallMerge));
        IList<Element> collected = algorithm.PerimeterEnabled
            ? DimensionRunProfile.MeasureDuration("View elements", () => ViewHelper.CollectVisibleElements(state.Doc, state.View, _collectCategories))
            : [];
        state.ThickWalls = RoomHoleTargetCollector.CollectThickWallAxes(state.View, run.CutZ, state.WallMerge);
        state.TraceIds = new TraceIds();
        DimLineJournal.SetTraceIds(state.TraceIds);
        state.PerimeterLines = algorithm.PerimeterEnabled
            ? DimensionRunProfile.MeasureDuration("Perimeter", () => BuildPerimeter(state.View, collected, state.Hosts, state.ThickWalls, state.TraceIds).ToList())
            : [];
        if (algorithm.PerimeterEnabled && state.PerimeterLines.Count == 0)
        {
            return ReportFailure("Не удалось определить наружный контур здания.", "No outer perimeter found.");
        }

        return null;
    }

    private static DimensionResult? ConfirmForeignReplacement(DimensionRunState state)
    {
        int foreign = state.Algorithm.ReplaceExistingDimensions ? ExistingLinearDimensionPolicy.CountReplaceableForeignDimensions(state.View) : 0;
        if (foreign > 0 && !(state.ReplaceForeignDimensions ?? ConfirmForeignDimensionDeletion(foreign)))
        {
            return ReportFailure("Построение отменено. Существующие размеры сохранены.", $"Replacement of {foreign} existing linear dimensions declined.");
        }

        return null;
    }

    // The group body: each phase either proceeds or stops the run; a stop rolls the whole group back.
    private static void RunGroupPhases(DimensionRunState state)
    {
        DeletePreviousDimensions(state);
        if (state.Stopped)
        {
            return;
        }

        CollectFaceInputs(state);
        if (state.Stopped)
        {
            return;
        }

        using (var geometry = new PlanLineDimensioner.GeometryCache(state.Run.CutZ, state.WallMerge))
        {
            BuildRunContexts(state, geometry);
            if (state.Stopped)
            {
                return;
            }

            BuildAndSelectLines(state, geometry);
            if (state.Stopped)
            {
                return;
            }

            SkipCoveredChains(state, afterPlanning: false);
            if (state.Stopped)
            {
                return;
            }

            PrepareChains(state);
            if (state.Stopped)
            {
                return;
            }
        }

        if (state.Stopped)
        {
            return;
        }

        state.Hosts!.DropSolids();
        RefreshRetainedScores(state);
        PlanPositions(state);
        SkipCoveredChains(state, afterPlanning: true);
        if (state.Stopped)
        {
            return;
        }

        state.PlanForecast = state.LinePlacement?.Verification;
        DrawDiagnosticLines(state);
        if (state.Stopped)
        {
            return;
        }

        if (!state.Algorithm.DimensionsEnabled)
        {
            // The group commits with only diagnostic lines and layers; the dispatch resolves the disabled notice.
            return;
        }

        CreateDimensions(state);
        if (state.Stopped)
        {
            return;
        }

        SolveTextLayout(state);
        if (state.Stopped)
        {
            return;
        }

        ApplyText(state);
        if (state.Stopped)
        {
            return;
        }

        VerifyRun(state);
        if (state.Stopped)
        {
            return;
        }

        RestoreVisibility(state);
    }

    private static void DeletePreviousDimensions(DimensionRunState state)
    {
        state.LockedOutlines = DimensionRunProfile.MeasureDuration(
            "Delete previous AUTODIM",
            () => TransactionHelper.CreateTransaction(
                state.Doc,
                "Delete Previous AUTODIM",
                () =>
                {
                    DebugLineHelper.RemovePreviousDebugLines(state.Doc, state.View, extraStyleNames: DimLineStyles.Previous);
                    return state.Algorithm.ReplaceExistingDimensions
                        ? ExistingLinearDimensionPolicy.DeleteReplaceableDimensions(state.View, state.Run.CutZ)
                        : state.Algorithm.DimensionsEnabled ? ExistingLinearDimensionPolicy.CollectExistingOutlines(state.View, state.Run.CutZ) : [];
                }));
    }

    private static void CollectFaceInputs(DimensionRunState state)
    {
        state.FaceTable = new FaceTable();
        state.DimensionAxes = ExistingLinearDimensionPolicy.CollectDimensionAxes(state.View);
        state.ExistingLines = [.. state.DimensionAxes.Select(static axis =>
        {
            double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
            XYZ mid = axis.Start + (axis.Direction * (axis.Length * 0.5));
            return LabelGeometry.CreateDimensionLineQuad(
                new LabelPoint(mid.X, mid.Y),
                new LabelPoint(axis.Direction.X, axis.Direction.Y),
                axis.Length * 0.5,
                overhangFt);
        })];
        state.Session = new DimensionTextLayoutSession(
            state.View.Scale,
            state.Hosts!,
            state.LockedOutlines,
            logLayoutDetail: DimLineJournal.IsDebugEnabled(DimStep.Creation),
            existingDimensionLines: state.ExistingLines);
    }

    private static void BuildRunContexts(DimensionRunState state, PlanLineDimensioner.GeometryCache geometry)
    {
        state.GridNotes = geometry.GridNotes;
        foreach (DimStepState step in state.Algorithm.GetStepsInGroup(StageGroup.Preparation))
        {
            if (step.Enabled && state.Algorithm.PerimeterEnabled)
            {
                DimensionRunProfile.MeasureDuration(DimensionSettingsCatalog.GetStage(step.Step).Title, () => geometry.LoadWalls(state.Doc, state.Hosts!));
                DimLineJournal.LogStageMessage(DimLineStyles.Faces, $"cached {geometry.WallCount} walls ({geometry.SideFaceCount} side faces, {geometry.SolidFaceCount} solid faces)");
                DimLineJournal.CaptureSnapshot(DimLineStyles.Faces, rooms: null, state.PerimeterLines);
            }
        }

        var references = new DimensionReferenceCounter(state.View, geometry, state.Hosts!, state.Run, state.LockedOutlines);
        RoomHoleTargetCollector.RunWallSets wallSets = RoomHoleTargetCollector.CollectRunWallSets(
            state.View, state.Run.CutZ, state.ThickWalls, state.DimensionAxes, state.Algorithm.IsEnabled(DimStep.Planning), state.WallMerge);
        state.Clearance = wallSets.ClearanceWalls;
        state.Scoring = new DimLineContext(state.View, references, wallSets.WallAxes, state.ThickWalls, state.TraceIds)
        {
            BuildingCenter = state.Hosts!.VisibleWallCenter,
            ShiftObstacles = wallSets.ShiftObstacles,
            GapObstacles = new OutlineObstacleSet(wallSets.GapObstacles, state.Hosts.CollectDepthFrames, direction =>
            [
                .. state.Hosts.CollectHostFrames(direction).Select(static host => (host.HostId, host.Frame)),
                .. state.LockedOutlines.Select(static text => (0L, text.ToQuad())),
                .. state.ExistingLines.Select(static outline => (0L, outline)),
            ]),
            ColumnCenters = RoomHoleTargetCollector.CollectColumnCenters(state.View, state.Run.CutZ),
        };
        state.PlacementContext = new DimensionRunContext(state.Session, state.Run, state.Scoring, state.FaceTable);
    }

    private static void BuildAndSelectLines(DimensionRunState state, PlanLineDimensioner.GeometryCache geometry)
    {
        state.Lines = DimensionRunProfile.MeasureDuration(
            "Room lines and duplicate selection",
            () => RoomBoundaryPipeline.BuildAndSelectLines(state.View, state.Hosts!, state.Algorithm, state.PerimeterLines, geometry, state.PlacementContext));
        if (state.Lines.IsEmpty)
        {
            state.Stop(RunOutcome.NoLines);
            return;
        }

        state.Lines = RoomBoundaryPipeline.MergeAcrossPlan(state.Hosts!, state.Algorithm, state.Lines, state.Scoring);
        if (state.Lines.IsEmpty)
        {
            state.Stop(RunOutcome.NoLines);
            return;
        }

        // Merged lines are new, so their references are prepared again; removal already ran in stage 09.
        state.Lines = DimensionRunProfile.MeasureDuration(
            "Reference faces",
            () => DuplicateLineSelection.PrepareReferences(state.View, state.Lines, geometry, state.Hosts!, state.Run, state.FaceTable,
                includeCrossingWalls: state.Algorithm.IsEnabled(DimStep.Dimensions)));
    }

    private static void SkipCoveredChains(DimensionRunState state, bool afterPlanning)
    {
        if (state.ExistingPairs is null)
        {
            return;
        }

        // shortcut: skip only a chain whose faces existing dimensions already join; a partly covered chain stays whole, not trimmed.
        int skipped = state.Lines.RemoveAll(line => CoveredByExisting(state, line));
        if (skipped > 0)
        {
            state.SkippedExisting += skipped;
            if (afterPlanning)
            {
                state.LinePlacement = null;
                _logger.LogWarning("Existing dimensions: skipped {Count} chains after planning.", skipped);
            }
            else
            {
                _logger.LogWarning("Existing dimensions: skipped {Count} chains already covered.", state.SkippedExisting);
            }
        }

        if (state.Lines.IsEmpty)
        {
            state.Stop(RunOutcome.NoLines);
        }
    }

    private static bool CoveredByExisting(DimensionRunState state, DimLine line)
    {
        string[] references = [.. state.FaceTable.Resolve(line.ReferenceKeys).Select(face =>
            ExistingLinearDimensionPolicy.ReferenceKey(state.Doc, face.Reference))];
        bool covered = state.ExistingPairs!.Covers(references);
        if (covered)
        {
            _logger.LogWarning("Existing dimensions: chain #{Trace} skipped, all {Count} references already measured.", line.TraceId, references.Length);
        }

        return covered;
    }

    private static void PrepareChains(DimensionRunState state)
    {
        LogLinesFingerprint(state.Lines.Rooms, state.Lines.Perimeter);
        int removedShortReferences = DuplicateSegmentRemoval.RemoveShortAuxiliaryReferences(state.PlacementContext, state.Lines);
        if (state.Algorithm.IsEnabled(DimStep.Dimensions))
        {
            if (removedShortReferences > 0)
            {
                DimensionChainRequests.RefreshPlacementScores(state.PlacementContext, state.Lines);
            }

            state.Lines = DimensionRunProfile.MeasureDuration(
                DimensionSettingsCatalog.GetStage(DimStep.Dimensions).Title,
                () => DuplicateSegmentRemoval.RemoveDuplicateSegments(state.PlacementContext, state.Lines));
        }

        if (state.Lines.IsEmpty)
        {
            state.Stop(RunOutcome.NoLines);
        }
    }

    private static void RefreshRetainedScores(DimensionRunState state)
    {
        if (state.Algorithm.IsEnabled(DimStep.Dimensions))
        {
            DimLineJournal.CaptureSnapshot(DimLineStyles.References, state.Lines.Rooms, state.Lines.Perimeter);
        }

        DimensionChainRequests.RefreshPlacementScores(state.PlacementContext, state.Lines);
    }

    private static void PlanPositions(DimensionRunState state)
    {
        if (state.Algorithm.IsEnabled(DimStep.Planning))
        {
            DimensionPlan.Result placement = DimensionRunProfile.MeasureDuration(
                DimensionSettingsCatalog.GetStage(DimStep.Planning).Title,
                () => DimensionPlan.OptimizeLinePositions(state.PlacementContext, state.Lines, state.Clearance));
            state.LinePlacement = placement;
            state.Lines = placement.Lines;
            DimLineJournal.CaptureSnapshot(DimLineStyles.Planning, state.Lines.Rooms, state.Lines.Perimeter);
        }
    }

    private static void DrawDiagnosticLines(DimensionRunState state)
    {
        if (!TransactionHelper.CreateTransaction(state.Doc, "AutoDIM lines", () =>
            {
                DimLineJournal.DrawLines(state.Doc, state.View, state.TraceIds, state.Run);
                DimStyleToggle.ShowLayers(state.Doc, state.View, state.Algorithm);
            }))
        {
            state.Fail("Не удалось сохранить диагностические линии. Изменения вида отменены.");
        }
    }

    private static void CreateDimensions(DimensionRunState state)
    {
        state.CategoryVisibility = new DimensionCategoryVisibility(state.View, DimStyleToggle.GetDimensionsCategory(state.Doc).Id);
        DimensionRunProfile.MeasureDuration("Create dimensions", () => TransactionHelper.CreateTransaction(state.Doc, "Create Dimensions", () =>
        {
            state.CategoryVisibility.SetShown(true);
            _ = TextShiftHelper.TryEnableTypeLeader(state.Run.HorizontalType);
            _ = TextShiftHelper.TryEnableTypeLeader(state.Run.VerticalType);

            DimensionPlacementResult placement = DimensionRunProfile.MeasureDuration(
                "Dimension chains",
                () => DimensionPlacement.CreateDimensionsInOrder(state.View, state.PlacementContext, state.Lines));
            state.PlacementExpected = placement.Expected;
            state.DimensionsComplete = placement.Complete;
            state.CreatedDimensions = placement.Created.Count;
            LogGrids(placement.Grids, state.GridNotes, placement.GridRetries);
            state.Lines = RunLines.FromLines(placement.Lines);
            DimLineJournal.CaptureSnapshot(DimLineStyles.Text, state.Lines.Rooms, state.Lines.Perimeter);
            DimLineJournal.DrawLines(state.Doc, state.View, state.TraceIds, state.Run);
            DimStyleToggle.ShowLayers(state.Doc, state.View, state.Algorithm);
            state.TextCaptured = DimensionRunProfile.MeasureDuration("Read dimension text", state.Session.CaptureTextPositions);
            return state.Session;
        }));

        if (state.CreatedDimensions == 0)
        {
            state.Stop(RunOutcome.NoDimensions);
        }
    }

    private static void SolveTextLayout(DimensionRunState state)
    {
        state.Solved = DimensionRunProfile.MeasureDuration(
            "Find text positions", () => state.Session.CalculateTextLayout(state.LinePlacement?.TextLayout));
        state.FactConflicts = state.Session.BuildConflictReport(state.Solved);
        if (state.PlanForecast is not null)
        {
            PlanVerification.Creation comparison = PlanVerification.CompareCreation(state.PlanForecast, [.. state.Session.Landed], state.Solved, state.FactConflicts);
            state.CreationCheck = comparison;
            foreach ((bool warning, string text) in PlanVerification.DescribeCreation(state.PlanForecast, comparison, state.Solved.UnresolvedCount, state.FactConflicts.Pairs.Length, state.Solved.Placements.Length))
            {
                if (warning)
                {
                    _logger.LogWarning("{Placement}", text);
                }
                else
                {
                    _logger.LogInformation("{Placement}", text);
                }
            }
        }
    }

    private static void ApplyText(DimensionRunState state)
    {
        state.TextResult = DimensionRunProfile.MeasureDuration(
            "Apply text positions",
            () => TransactionHelper.CreateTransaction(state.Doc, "Apply Dimension Text", () =>
            {
                LabelViewApplyResult applied = state.Session.ApplyTextPositions(state.Solved);
                if (state.Algorithm.DebugEnabled[DimStep.Creation])
                {
                    DebugLineHelper.PlanDebugLineAppearance text = DimLineJournal.CreateStageAppearance(state.View, DimLineStyles.Text);
                    state.TextContourLineCount = state.Session.DrawTextContours(state.View, text);
                }

                return applied;
            }));
        if (state.TextResult.AbortTransaction)
        {
            state.Fail("Не удалось применить позиции размерного текста. Изменения вида отменены.");
        }
    }

    private static void VerifyRun(DimensionRunState state)
    {
        (int confirmedU, int confirmedC, int unreadText) = state.Session.MeasureAppliedLayout(state.Solved, state.TextResult);
        (ChainFact[] confirmedChains, int unreadMeasurements) = state.Session.ReadAcceptedMeasurements();
        PlanVerification.Verdict verdict = DimensionRunProfile.MeasureDuration(
            "Verify measurements",
            () => PlanVerification.Judge(state.PlanForecast, state.CreationCheck, state.PlacementExpected,
                new(confirmedChains, unreadMeasurements, state.Solved.UnresolvedCount, state.FactConflicts.Pairs.Length, new(confirmedU, confirmedC, unreadText)),
                new(state.TextResult, state.DimensionsComplete, state.TextCaptured, state.ExistingCount, state.SkippedExisting), state.TraceIds));
        PlanVerification.Measurements measurements = verdict.Measurements;
        _logger.LogInformation(
            "Quality after Apply: U {U}, C {C}, X {X}, D {D}; required {Kept}/{Required}, exact R0 lost {ExactLost}; duplicate faces {Faces}, segments {Segments}; unread measurements {Unread}, text {UnreadText}.",
            confirmedU, confirmedC, measurements.X, measurements.D, verdict.Required - measurements.Lost.Length, verdict.Required, measurements.ExactLost.Length,
            measurements.DuplicateFaces, measurements.DuplicateSegments, measurements.Unread, unreadText);
        if (verdict.RollbackMessage is not null)
        {
            _logger.LogError("Measurements not preserved: lost {Lost}, unread {Unread}; {Measures}. Rolling back view.", measurements.Lost.Length, measurements.Unread, measurements.LostDetails);
            state.Fail(verdict.RollbackMessage);
            return;
        }

        state.CompletedResult = verdict.Result;
        if (!verdict.QualityComplete)
        {
            if (state.ExistingCount > 0)
            {
                _logger.LogWarning("Existing dimensions are preserved but not included in the quality audit; review the result.");
            }
            else
            {
                _logger.LogWarning("Quality needs review; required measurements are preserved. Keeping dimensions with diagnostics.");
            }
        }
    }

    private static void RestoreVisibility(DimensionRunState state)
    {
        bool visibilityCommitted = TransactionHelper.CreateTransaction(state.Doc, "DIM visibility", () => state.CategoryVisibility!.Restore(), _logger);
        var actual = new DimensionCategoryVisibility(state.View, DimStyleToggle.GetDimensionsCategory(state.Doc).Id);
        visibilityCommitted &= actual.Matches(state.CategoryVisibility!);
        _logger.LogInformation("{Visibility} Restored={Restored}.", actual.Describe(), visibilityCommitted);
        if (!visibilityCommitted)
        {
            state.Fail("Не удалось применить видимость размеров. Изменения вида отменены.");
        }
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
        var dialog = new Autodesk.Revit.UI.TaskDialog("Замена размеров")
        {
            MainInstruction = $"Заменить существующие линейные размеры ({count})?",
            MainContent = "На зависимом виде замена затронет только размеры в его границах. Заблокированные размеры и размеры по осям сохранятся. Для отмены используйте команду Revit «Отменить».",
            CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Yes | Autodesk.Revit.UI.TaskDialogCommonButtons.No,
            DefaultButton = Autodesk.Revit.UI.TaskDialogResult.No,
        };
        return dialog.Show() == Autodesk.Revit.UI.TaskDialogResult.Yes;
    }

    private static DimensionResult ReportFailure(string message, string? detail = null, Exception? exception = null)
    {
        _logger.LogError(exception, "{Reason}", detail ?? message);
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
