using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using System.Globalization;
using Candidate = ClashWorksModule.Core.ClashOpeningDecision.Candidate<Autodesk.Revit.DB.Element>;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningPreview(
    ClashIssue Issue,
    bool IsWall,
    string SummaryText,
    string ButtonLabel,
    bool CanExecute,
    string[] AvailableSymbols,
    OverlaySegment[] PreviewSegments,
    bool IsError = false,
    bool ResolveOnly = false);

internal sealed record ClashOpeningExecutionResult(
    bool Succeeded,
    string Message,
    ClashOpeningPreview? UpdatedPreview,
    bool ResolveNow = false);

/// <summary>One clash whose task or opening is previewed. <see cref="PhaseId"/> is the phase of the view the clash is shown on.</summary>
internal sealed record OpeningPreviewRequest(
    Document Document,
    ClashIssue Issue,
    ClashOpeningElement First,
    ClashOpeningElement Second,
    ClashOpeningSettings Settings,
    ElementId? PhaseId = null,
    PreExtractedClashSolids? PreExtracted = null);

/// <summary>One plan: the clashes it serves and what they need. <paramref name="Clash"/> names the request in the log.</summary>
internal sealed record OpeningPlanRequest(
    Document Document,
    IReadOnlyList<(ClashOpeningElement First, ClashOpeningElement Second)> Pairs,
    ClashOpeningSettings Settings,
    string Clash,
    ElementId? PhaseId = null,
    PreExtractedClashSolids? PreExtracted = null);

internal static class ClashOpeningTask
{
    private sealed record Placement(XYZ Point, double Width, double Height, double Thickness);

    private sealed record ResolvedPair(ClashOpeningElement Host, ClashOpeningElement Source, ClashOpeningServiceKind Kind);

    // What every step of one plan works with. The frame belongs to the plan once it is built.
    private sealed record PlanScope(Document Document, string Clash, ClashOpeningMode Mode, Transform Frame, ElementId? PhaseId, ResolvedPair Primary)
    {
        public bool IsWall => Primary.Host.Element is Wall;
    }

    // What the clashes are measured against and in: the host's solids and depth, the opening axes, and what the zoom already extracted.
    private sealed record HostContext(
        Transform Frame,
        (double Min, double Max) Depth,
        double SlabOverhang,
        IReadOnlyList<Solid> Solids,
        bool Cached,
        PreExtractedClashSolids? PreExtracted);

    // The host and the clashes, measured in the opening axes. The extracted host solids are disposed once the plan is built.
    private sealed record PlanMeasurements(
        (double Min, double Max) Depth,
        double SlabOverhang,
        IReadOnlyList<Solid> HostSolids,
        Box3D? HostBox,
        Box3D Required,
        string[] PairKeys,
        double ClearanceFeet,
        ClashOpeningPipeDrift? LonePipeDrift,
        ExtractedElementGeometry? ExtractedHost);

    // The types a plan can place and the one it chose. Bundled: the family shipped with the plugin, loaded on execution.
    private sealed record SymbolChoice(FamilySymbol[] Symbols, bool Bundled, FamilySymbol? SelectedSymbol)
    {
        public static readonly SymbolChoice None = new([], false, null);
    }

    // What the plan selected and what is done with it.
    private sealed record PlanDecision(
        Candidate? Match,
        ClashOpeningDecision.Resolution Resolution,
        SymbolChoice Symbols,
        HostedOpeningFamily? OpeningFamily);

    private sealed record OpeningPlan(
        ClashOpeningElement Host,
        ClashOpeningMode Mode,
        ClashOpeningActionKind Action,
        bool IsWall,
        Transform Frame,
        (double Min, double Max) Depth,
        Level Level,
        double SlabOverhang,
        double ClearanceFeet,
        Box3D RequiredBox,
        Box3D SizedBox,
        string[] PairKeys,
        SymbolChoice Symbols,
        Element? ExistingElement,
        string? HostBoundsWarning,
        HostedOpeningFamily? OpeningFamily,
        bool IsRoundTask,
        ClashOpeningPipeDrift? LonePipeDrift,
        string Clash) : IDisposable
    {
        public bool BundledTask => Symbols.Bundled;

        public FamilySymbol[] AvailableSymbols => Symbols.Symbols;

        public FamilySymbol? SelectedSymbol => Symbols.SelectedSymbol;

        public void Dispose() => Frame.Dispose();
    }

    private sealed record TaskUpdateContext(
        FamilySymbol Symbol,
        Level Level,
        double SlabOverhang,
        string PairData,
        Placement Placement,
        Box3D Box);

    private const double Tolerance = ClashOpeningSizing.Tolerance;

    // Thin partitions and finishes are cut on site without a task.
    private const int MinHostThicknessMm = 100;

    // GloryHole's slab tasks stand 50 mm above the slab, as its own placement does.
    private const double SlabOverhangMm = 50;

    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningTask));

    // shortcut: axes guessed (width along the wall / plan X, height up, «Толщина» across the host); the measured body is checked against the required box, so a wrong guess rolls back instead of misplacing — fix the names here after a test placement.
    private static readonly string[] _bundledWidth = ["Ширина проема"];
    private static readonly string[] _bundledHeight = ["Высота проема"];
    private static readonly string[] _bundledThickness = ["Толщина"];

    public static bool IsOpeningPair(Element first, Element second) =>
        (first is Wall or Floor && ClashOpeningGeometry.TryGetServiceKind(second, out _))
        || (second is Wall or Floor && ClashOpeningGeometry.TryGetServiceKind(first, out _));

    public static ClashOpeningPreview? TryBuildPreview(OpeningPreviewRequest request)
    {
        if (!IsOpeningPair(request.First.Element, request.Second.Element))
        {
            return null;
        }

        try
        {
            var planRequest = new OpeningPlanRequest(
                request.Document, [(request.First, request.Second)], request.Settings, request.Issue.Name, request.PhaseId, request.PreExtracted);
            using OpeningPlan plan = BuildPlan(planRequest);
            return ToPreview(request.Issue, plan);
        }
        catch (ClashOpeningException ex)
        {
            // The preview shows the reason; this is the only line written for it.
            _logger.LogWarning(ex, "Clash {Clash}: opening preview unavailable: {Reason}", request.Issue.Name, ex.Message);
            return UnavailablePreview(request, ex.Message);
        }
    }

    private static ClashOpeningPreview UnavailablePreview(OpeningPreviewRequest request, string reason)
    {
        ClashOpeningElement host = request.First.Element is Wall or Floor ? request.First : request.Second;
        bool isWall = host.Element is Wall;
        ClashOpeningMode mode = request.Settings.ResolveMode(host.Link is null);
        string[] symbolNames = mode == ClashOpeningMode.Task
            ? LoadSymbols(request.Document, isWall).Symbols.Select(symbol => symbol.Name).ToArray()
            : [];
        return new ClashOpeningPreview(
            request.Issue,
            isWall,
            reason,
            ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, mode),
            CanExecute: false,
            symbolNames,
            [],
            IsError: true);
    }

    /// <param name="resolveOnly">
    /// The button promised nothing but the report entry, for a task or opening that was in place. If it has moved or gone
    /// since, nothing is placed in its stead.
    /// </param>
    public static ClashOpeningExecutionResult Execute(UIDocument uiDocument, OpeningPlanRequest request, ClashIssue? singleIssue, bool resolveOnly)
    {
        if (request.Pairs.Count == 0)
        {
            return new ClashOpeningExecutionResult(false, "Выберите коллизии для создания задания или отверстия.", null);
        }

        Document document = uiDocument.Document;
        using OpeningPlan plan = BuildPlan(request);

        if (plan.Action == ClashOpeningActionKind.AlreadyCurrent && plan.ExistingElement is { } current)
        {
            uiDocument.Selection.SetElementIds([current.Id]);
            uiDocument.RefreshActiveView();
            string noun = plan.Mode == ClashOpeningMode.Opening ? "Отверстие" : "Задание";
            ClashOpeningPreview? preview = singleIssue is null ? null : ToPreview(singleIssue, plan);
            // Nothing is placed: the clash is resolved right away, whatever the auto-resolve setting says.
            return new ClashOpeningExecutionResult(true, $"{noun} уже актуально (ID {ElementIdHelper.GetRaw(current.Id)}).", preview, ResolveNow: true);
        }

        if (resolveOnly)
        {
            const string changed = "Модель изменилась: задание или отверстие больше не на месте. Проверьте расчёт и нажмите кнопку ещё раз.";
            return new ClashOpeningExecutionResult(false, changed, singleIssue is null ? null : ToPreview(singleIssue, plan));
        }

        (ElementId id, string message) = plan.Mode == ClashOpeningMode.Opening
            ? ExecuteOpening(document, plan)
            : ExecuteTask(document, plan);

        uiDocument.Selection.SetElementIds([id]);
        uiDocument.RefreshActiveView();

        ClashOpeningPreview? updatedPreview = singleIssue is null
            ? null
            : ToPreview(singleIssue, plan, ElementIdHelper.GetRaw(id));
        return new ClashOpeningExecutionResult(true, message, updatedPreview);
    }

    private static OpeningPlan BuildPlan(OpeningPlanRequest request)
    {
        ClashOpeningSettings settings = request.Settings.Sanitize();
        List<ResolvedPair> pairs = ResolvePairs(request.Pairs);
        ResolvedPair primary = pairs[0];
        ClashOpeningMode mode = settings.ResolveMode(primary.Host.Link is null);
        if (mode == ClashOpeningMode.Opening && primary.Host.Element is Wall { WallType.Kind: not WallKind.Basic })
        {
            throw new ClashOpeningException("Вырезание проёма поддерживается только для базовых стен. Переключите режим в ⚙ на «Задание».");
        }

        Transform frame = ClashOpeningGeometry.CreateFrame(primary.Host, primary.Source);
        var scope = new PlanScope(request.Document, request.Clash, mode, frame, request.PhaseId, primary);
        PlanMeasurements? measured = null;
        try
        {
            measured = Measure(scope, request, pairs, settings);
            Level level = ResolveLevel(request.Document, primary.Host);
            SymbolChoice choice = mode == ClashOpeningMode.Task ? LoadSymbols(request.Document, scope.IsWall) : SymbolChoice.None;
            PlanDecision decision = Decide(scope, measured, settings, level, choice);
            ClashOpeningDecision.Resolution resolution = decision.Resolution;

            string? warning = ClashOpeningGeometry.CheckHostBoundsWarning(measured.HostBox, resolution.Sized);
            // One line per plan, preview included: it answers why the button offers what it does.
            _logger.LogInformation(
                "Clash {Clash}: opening plan: mode={Mode}, pairs={Pairs}, phase={Phase}, required={Required}, existing={Existing}, action={Action}, sized={Sized} (mm)",
                scope.Clash, mode, pairs.Count, DescribePhase(request.PhaseId),
                ClashGeometryBounds.DescribeMm(measured.Required), ClashOpeningSearch.Describe(decision.Match),
                resolution.Action, ClashGeometryBounds.DescribeMm(resolution.Sized));
            return new OpeningPlan(
                primary.Host,
                mode,
                resolution.Action,
                scope.IsWall,
                frame,
                measured.Depth,
                level,
                measured.SlabOverhang,
                measured.ClearanceFeet,
                resolution.EffectiveRequired,
                resolution.Sized,
                measured.PairKeys,
                decision.Symbols,
                decision.Match?.Element,
                warning,
                decision.OpeningFamily,
                decision.Match is { IsRound: true },
                measured.LonePipeDrift,
                scope.Clash);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
        finally
        {
            measured?.ExtractedHost?.Dispose();
        }
    }

    private static string DescribePhase(ElementId? phaseId) =>
        phaseId is { } phase ? ElementIdHelper.GetRaw(phase).ToString(CultureInfo.InvariantCulture) : "-";

    private static List<ResolvedPair> ResolvePairs(IReadOnlyList<(ClashOpeningElement First, ClashOpeningElement Second)> pairs)
    {
        var resolved = new List<ResolvedPair>(pairs.Count);
        var seenPairs = new HashSet<string>(StringComparer.Ordinal);
        foreach ((ClashOpeningElement first, ClashOpeningElement second) in pairs)
        {
            ClashOpeningElement host = first.Element is Wall or Floor ? first : second;
            ClashOpeningElement source = ReferenceEquals(host, first) ? second : first;
            if (host.Element is not (Wall or Floor) || !ClashOpeningGeometry.TryGetServiceKind(source.Element, out ClashOpeningServiceKind kind))
            {
                throw new ClashOpeningException("Выберите коллизии стены или перекрытия с трубой, воздуховодом или лотком.");
            }
            if (resolved.Count > 0 && !string.Equals(resolved[0].Host.Key, host.Key, StringComparison.Ordinal))
            {
                throw new ClashOpeningException("Для общего отверстия выберите коллизии одной стены или перекрытия.");
            }
            if (seenPairs.Add(source.Key + "\n" + host.Key))
            {
                resolved.Add(new ResolvedPair(host, source, kind));
            }
        }
        return resolved;
    }

    // The host's depth, its solids in the opening axes, and the box the clashes need. Solids the zoom already extracted are
    // reused; fresh ones are handed back for the caller to dispose.
    private static PlanMeasurements Measure(PlanScope scope, OpeningPlanRequest request, List<ResolvedPair> pairs, ClashOpeningSettings settings)
    {
        (double Min, double Max) depth = ClashOpeningGeometry.MeasureHostDepth(scope.Primary.Host, scope.Frame);
        if (depth.Max - depth.Min < UnitManager.MmToFoot(MinHostThicknessMm) - Tolerance)
        {
            throw new ClashOpeningException($"Конструкция тоньше {MinHostThicknessMm} мм: отверстие и задание не нужны.");
        }
        double slabOverhang = scope.Mode == ClashOpeningMode.Task && !scope.IsWall ? UnitManager.MmToFoot(SlabOverhangMm) : 0;

        ExtractedElementGeometry? extracted = null;
        IReadOnlyList<Solid> hostSolids;
        bool hostCached = false;
        if (request.PreExtracted is { } preExtracted && preExtracted.TryGet(scope.Primary.Host.Element, out IReadOnlyList<Solid> cached, out bool cachedHasMeshes))
        {
            ClashOpeningGeometry.RequireValidSolids(cached, cachedHasMeshes);
            hostSolids = cached;
            hostCached = true;
        }
        else
        {
            extracted = ClashOpeningGeometry.ExtractHostSolids(scope.Primary.Host);
            hostSolids = extracted.Solids;
        }

        try
        {
            var host = new HostContext(scope.Frame, depth, slabOverhang, hostSolids, hostCached, request.PreExtracted);
            (Box3D required, double maxClearanceMm) = MeasureRequired(pairs, settings, host);
            using Transform toOpening = scope.Frame.Inverse;
            // The in-plane drift of a lone straight pipe across the host: what a round opening has to hold.
            ClashOpeningPipeDrift? lonePipeDrift = pairs.Count == 1
                ? ClashOpeningSearch.MeasurePipeDrift(pairs[0].Source, toOpening, depth.Max - depth.Min)
                : null;
            return new PlanMeasurements(
                depth,
                slabOverhang,
                hostSolids,
                ClashGeometryBounds.MeasureSolids(hostSolids, toOpening),
                required,
                pairs.Select(pair => pair.Source.Key + "\n" + pair.Host.Key).ToArray(),
                UnitManager.MmToFoot(maxClearanceMm),
                lonePipeDrift,
                hostCached ? null : extracted);
        }
        catch
        {
            extracted?.Dispose();
            throw;
        }
    }

    // The box every clash needs with its clearance: the union of them, and the largest clearance among them.
    private static (Box3D Required, double MaxClearanceMm) MeasureRequired(List<ResolvedPair> pairs, ClashOpeningSettings settings, HostContext host)
    {
        double maxClearanceMm = 0;
        Box3D? combined = null;
        foreach (ResolvedPair pair in pairs)
        {
            Box3D body = ClashOpeningGeometry.MeasureSource(pair.Source, SourceContext(pair, host));
            double clearanceMm = settings.GetClearanceMm(pair.Kind);
            maxClearanceMm = Math.Max(maxClearanceMm, clearanceMm);
            double minDepth = host.Depth.Min - host.SlabOverhang;
            double maxDepth = host.Depth.Max + host.SlabOverhang;
            Box3D singleRequired = ClashOpeningSizing.ExpandWithClearance(body, UnitManager.MmToFoot(clearanceMm), minDepth, maxDepth);
            combined = combined is { } current ? current.Union(singleRequired) : singleRequired;
        }
        return (combined!.Value, maxClearanceMm);
    }

    // The zoom's solids of a source are used only when it extracted the host as well; then their intersection is known too.
    private static SourceMeasurementContext SourceContext(ResolvedPair pair, HostContext host)
    {
        if (!host.Cached || host.PreExtracted is not { } preExtracted
            || !preExtracted.TryGet(pair.Source.Element, out IReadOnlyList<Solid> solids, out bool hasMeshes))
        {
            return new SourceMeasurementContext(pair.Kind, host.Frame, host.Depth, host.Solids);
        }
        return new SourceMeasurementContext(pair.Kind, host.Frame, host.Depth, host.Solids, solids, hasMeshes, preExtracted.HasSolidIntersection);
    }

    // What is done with the task or opening the search found, or with none: the action, and the box it is asked for or cut.
    private static PlanDecision Decide(PlanScope scope, PlanMeasurements measured, ClashOpeningSettings settings, Level level, SymbolChoice choice)
    {
        ElementId[] taskFamilies = scope.Mode == ClashOpeningMode.Task ? ClashOpeningSearch.FindTaskFamilies(scope.Document, scope.IsWall) : [];
        double mergeGap = UnitManager.MmToFoot(settings.MergeGapMm);
        var query = new ExistingTargetQuery(
            scope.Clash, scope.Document, scope.Primary.Host, scope.Mode, taskFamilies, measured.PairKeys, scope.Frame, measured.Depth,
            measured.Required, mergeGap, scope.PhaseId);
        var sizing = new ClashOpeningDecision.Sizing(
            level.ProjectElevation, UnitManager.MmToFoot(settings.SizeStepMm), ElevationStep(scope, settings), scope.IsWall);
        var requirements = new ClashOpeningDecision.Requirements(
            measured.Required, measured.Depth.Min - measured.SlabOverhang, measured.Depth.Max + measured.SlabOverhang,
            mergeGap, measured.LonePipeDrift, sizing);

        SymbolChoice symbols = choice;
        (Candidate? match, ClashOpeningDecision.Resolution resolution) =
            ClashOpeningDecision.Plan(requirements, ClashOpeningSearch.FindCandidates(query), CheckTaskTypeAndLevel);

        HostedOpeningFamily? openingFamily = ResolveOpeningFamily(scope, measured, match, resolution);
        return new PlanDecision(match, resolution, symbols, openingFamily);

        bool CheckTaskTypeAndLevel(Candidate? candidate)
        {
            symbols = FollowTaskFamily(scope, candidate, choice, settings);
            return scope.Mode == ClashOpeningMode.Task && candidate?.Element is FamilyInstance task
                && (task.LevelId != level.Id || (symbols.SelectedSymbol is { } selected && task.Symbol.Id != selected.Id));
        }
    }

    // A floor opening is cut through the slab: nothing to snap its elevation to.
    private static double ElevationStep(PlanScope scope, ClashOpeningSettings settings) =>
        scope.Mode == ClashOpeningMode.Opening && !scope.IsWall ? 0 : UnitManager.MmToFoot(settings.ElevationStepMm);

    // Without the family (e.g. the 2023 wall family in older Revit) the mode falls back to a plain Revit opening; an older
    // native opening keeps being updated as a native opening.
    // Round only for a lone pipe whose section, drifting across the host, stays inside the square box's inscribed circle.
    private static HostedOpeningFamily? ResolveOpeningFamily(PlanScope scope, PlanMeasurements measured, Candidate? match, ClashOpeningDecision.Resolution resolution)
    {
        if (scope.Mode != ClashOpeningMode.Opening || match?.Element is Opening)
        {
            return null;
        }

        bool ownOpening = match is null or { TaggedForClash: true, HasOtherPairs: false };
        bool round = ownOpening
            && measured.LonePipeDrift is { } drift
            && ClashOpeningSizing.AllowsRound(resolution.Sized, resolution.EffectiveRequired, drift);
        return ClashOpeningHostedFamily.Resolve(scope.Document, scope.IsWall, preferRound: round);
    }

    // A task found in another task family (GloryHole's, or the bundled one while the plan falls back to GloryHole) is changed
    // in place rather than duplicated, so the plan follows that family.
    private static SymbolChoice FollowTaskFamily(PlanScope scope, Candidate? match, SymbolChoice choice, ClashOpeningSettings settings)
    {
        FamilySymbol[] symbols = choice.Symbols;
        FamilySymbol? selected = symbols.Length > 0
            ? ResolveSelectedSymbol(symbols, scope.IsWall, scope.Primary.Kind, scope.Primary.Source, settings)
            : null;
        if (scope.Mode != ClashOpeningMode.Task || match is not { Element: FamilyInstance found } || IsSameFamily(found, symbols))
        {
            return new SymbolChoice(symbols, choice.Bundled, selected);
        }

        symbols = SymbolsOf(scope.Document, found.Symbol.Family);
        return new SymbolChoice(
            symbols, ClashOpeningSearch.IsBundledTask(found), SelectSymbolOfFoundTask(scope, found, symbols, settings, match.TaggedForClash));
    }

    private static bool IsSameFamily(FamilyInstance task, FamilySymbol[] symbols) =>
        symbols.Length > 0 && task.Symbol.Family.Id == symbols[0].Family.Id;

    // The type a found task gets. ClashWorks' own follows the choice for this clash, as a new one would. One found by geometry
    // keeps its type, unless the choice saved for this host kind exists in its family.
    private static FamilySymbol? SelectSymbolOfFoundTask(PlanScope scope, FamilyInstance found, FamilySymbol[] symbols, ClashOpeningSettings settings, bool taggedForClash)
    {
        if (taggedForClash)
        {
            return ResolveSelectedSymbol(symbols, scope.IsWall, scope.Primary.Kind, scope.Primary.Source, settings);
        }

        string[] names = symbols.Select(symbol => symbol.Name).ToArray();
        string kept = ClashOpeningSymbolSelector.KeepOrPreferred(found.Symbol.Name, settings.GetPreferredSymbolName(scope.IsWall), names);
        return symbols.FirstOrDefault(symbol => string.Equals(symbol.Name, kept, StringComparison.OrdinalIgnoreCase)) ?? found.Symbol;
    }

    private static ClashOpeningPreview ToPreview(ClashIssue issue, OpeningPlan plan, long? appliedElementId = null)
    {
        double widthMm = UnitManager.FootToMm(plan.SizedBox.MaxX - plan.SizedBox.MinX, 1);
        double heightMm = UnitManager.FootToMm(plan.SizedBox.MaxY - plan.SizedBox.MinY, 1);
        double thicknessMm = UnitManager.FootToMm(plan.SizedBox.MaxZ - plan.SizedBox.MinZ, 1);
        double clearanceMm = UnitManager.FootToMm(plan.ClearanceFeet, 1);

        XYZ origin = new(
            (plan.SizedBox.MinX + plan.SizedBox.MaxX) / 2,
            plan.IsWall ? plan.SizedBox.MinY : (plan.SizedBox.MinY + plan.SizedBox.MaxY) / 2,
            plan.IsWall ? (plan.SizedBox.MinZ + plan.SizedBox.MaxZ) / 2 : plan.SizedBox.MaxZ);
        XYZ worldPoint = plan.Frame.OfPoint(origin);
        double offsetFeet = worldPoint.Z - plan.Level.ProjectElevation - plan.SlabOverhang;
        double elevationMm = UnitManager.FootToMm(offsetFeet, 1);

        ClashOpeningActionKind displayAction = appliedElementId.HasValue ? ClashOpeningActionKind.AlreadyCurrent : plan.Action;
        long? existingId = appliedElementId ?? (plan.ExistingElement is { } existing ? ElementIdHelper.GetRaw(existing.Id) : null);
        string[] symbolNames = plan.AvailableSymbols.Select(symbol => symbol.Name).ToArray();

        if (plan.Mode == ClashOpeningMode.Task && plan.SelectedSymbol is null && !plan.BundledTask)
        {
            string familyName = ClashOpeningTaskFamilies.LegacyName(plan.IsWall);
            return new ClashOpeningPreview(
                issue,
                plan.IsWall,
                $"Загрузите семейство GloryHole «{familyName}».",
                ClashOpeningPresentation.FormatButtonLabel(displayAction, plan.Mode),
                CanExecute: false,
                symbolNames,
                [],
                IsError: true);
        }

        var summaryInfo = new ClashOpeningSummaryInfo(
            displayAction,
            plan.IsWall,
            widthMm,
            heightMm,
            thicknessMm,
            elevationMm,
            plan.Level.Name,
            clearanceMm,
            existingId,
            plan.HostBoundsWarning);

        OverlaySegment[] segments = [];
        if (displayAction != ClashOpeningActionKind.AlreadyCurrent)
        {
            // The contour of what will be asked for: a circle for a round task or a round opening family, a box otherwise.
            bool round = plan.IsRoundTask || plan.OpeningFamily is { IsRound: true };
            segments = round
                ? ClashOpeningGeometry.BuildPreviewCylinderSegments(plan.Frame, plan.SizedBox)
                : ClashOpeningGeometry.BuildPreviewBoxSegments(plan.Frame, plan.SizedBox);
        }

        // A task or opening that was there before the press leaves only the report entry, so the button waits until the
        // clash can be marked resolved. The same state right after a placement leaves nothing to do, so the button stays off.
        bool resolveOnly = !appliedElementId.HasValue && displayAction == ClashOpeningActionKind.AlreadyCurrent;

        return new ClashOpeningPreview(
            issue,
            plan.IsWall,
            ClashOpeningPresentation.FormatSummary(summaryInfo),
            ClashOpeningPresentation.FormatButtonLabel(displayAction, plan.Mode),
            CanExecute: displayAction != ClashOpeningActionKind.AlreadyCurrent,
            symbolNames,
            segments,
            ResolveOnly: resolveOnly);
    }

    private static (ElementId Id, string Message) ExecuteTask(Document document, OpeningPlan plan)
    {
        if (plan.SelectedSymbol is null && !plan.BundledTask)
        {
            throw new ClashOpeningException($"Загрузите в проект семейство задания GloryHole «{ClashOpeningTaskFamilies.LegacyName(plan.IsWall)}».");
        }

        using Schema schema = ClashOpeningSearch.GetOrCreateSchema();
        string pairData = ReadPairData(plan, schema);
        string transactionName = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Обновить задание на отверстие",
            ClashOpeningActionKind.Merge => "Объединить задания на отверстие",
            _ => "Создать задание на отверстие",
        };

        ElementId id = RunTransaction(document, transactionName, "Проверьте семейство и доступ на запись.", () =>
        {
            // The bundled family is loaded in this transaction, so a rejected task rolls the load back too.
            FamilySymbol symbol = plan.BundledTask ? LoadBundledTaskSymbol(document, plan.SelectedSymbol?.Name) : plan.SelectedSymbol!;
            var context = new TaskUpdateContext(symbol, plan.Level, plan.SlabOverhang, pairData, TaskPlacement(plan), plan.SizedBox);
            using var subTransaction = new SubTransaction(document);
            if (subTransaction.Start() != TransactionStatus.Started)
            {
                throw new ClashOpeningException("Revit не смог начать вставку задания.");
            }

            // A task of a GloryHole family is never placed new: it is one found in the model, changed in place.
            FamilyInstance task = plan.ExistingElement is FamilyInstance existing
                ? UpdateTaskInstance(document, existing, plan, context)
                : InsertTaskInstance(document, plan, context);

            Box3D actual = RequirePlacedTask(task, plan, context);
            if (plan.ExistingElement is null
                && ClashOpeningSearch.FindSpatialDuplicateTask(document, task, plan.Frame, actual, plan.IsWall) is { } duplicate)
            {
                throw new ClashOpeningException($"Рядом уже есть совпадающее задание (ID {ElementIdHelper.GetRaw(duplicate.Id)}).");
            }

            using var entity = new Entity(schema);
            entity.Set(ClashOpeningSearch.PairField, pairData);
            task.SetEntity(entity);

            if (subTransaction.Commit() != TransactionStatus.Committed)
            {
                throw new ClashOpeningException("Revit отменил изменение задания.");
            }
            return task.Id;
        });

        double width = plan.SizedBox.MaxX - plan.SizedBox.MinX;
        double height = plan.SizedBox.MaxY - plan.SizedBox.MinY;
        double thickness = plan.SizedBox.MaxZ - plan.SizedBox.MinZ;
        string verb = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Задание обновлено",
            ClashOpeningActionKind.Merge => "Задания объединены",
            _ => "Задание создано",
        };
        string family = plan.BundledTask ? ClashOpeningTaskFamilies.BundledName : plan.SelectedSymbol!.FamilyName;
        _logger.LogInformation("Clash {Clash}: opening task {Action} succeeded: id={Id}, family={Family}, pairs={PairCount}",
            plan.Clash, plan.Action, ElementIdHelper.GetRaw(id), family, plan.PairKeys.Length);
        return (id, $"{verb} (ID {ElementIdHelper.GetRaw(id)}), {FormatDimensionsMm(width, height, thickness)}.");
    }

    // The pairs the task or opening already served come first: one merged into keeps the clashes it was tagged with.
    private static string ReadPairData(OpeningPlan plan, Schema schema)
    {
        var allKeys = new List<string>(plan.PairKeys);
        if (plan.ExistingElement is { } existing)
        {
            allKeys.InsertRange(0, ClashOpeningSearch.ReadStoredPairKeys(existing, schema));
        }
        return ClashOpeningSizing.FormatStoredPairs(allKeys);
    }

    // Where the insertion point of the task goes. GloryHole places a rectangular wall task at the bottom centre of the
    // wall's mid-depth, a round one at the circle centre; a slab task stands on its top face.
    private static Placement TaskPlacement(OpeningPlan plan)
    {
        Box3D box = plan.SizedBox;
        bool bottomCentre = plan.IsWall && !plan.IsRoundTask;
        var origin = new XYZ(
            (box.MinX + box.MaxX) / 2,
            bottomCentre ? box.MinY : (box.MinY + box.MaxY) / 2,
            plan.IsWall ? (box.MinZ + box.MaxZ) / 2 : box.MaxZ);
        return new Placement(plan.Frame.OfPoint(origin), box.MaxX - box.MinX, box.MaxY - box.MinY, box.MaxZ - box.MinZ);
    }

    private static (ElementId Id, string Message) ExecuteOpening(Document document, OpeningPlan plan)
    {
        using Schema schema = ClashOpeningSearch.GetOrCreateSchema();
        string pairData = ReadPairData(plan, schema);
        string transactionName = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Обновить отверстие",
            ClashOpeningActionKind.Merge => "Объединить отверстия",
            _ => "Вырезать отверстие",
        };

        ElementId id = RunTransaction(document, transactionName, "Проверьте геометрию конструкции.", () =>
        {
            Element created;
            if (plan.OpeningFamily is { } family)
            {
                // The plan drops the family when the existing element is a native opening, so here it is a hosted instance or nothing.
                created = ClashOpeningHostedFamily.Apply(
                    document, plan.ExistingElement as FamilyInstance, plan.Host.Element, plan.Level, family, plan.Frame, plan.SizedBox, plan.Depth);
            }
            else
            {
                // A native opening is recreated; so is a hosted instance whose family is unavailable (e.g. round wall family, no rectangular one).
                if (plan.ExistingElement is { } old)
                {
                    _ = document.Delete(old.Id);
                }
                created = CreateOpeningElement(document, plan);
            }
            document.Regenerate();

            using Transform toOpening = plan.Frame.Inverse;
            Box3D? actualBox = ClashOpeningSearch.ReadExistingOpeningBox(created, plan.Frame, toOpening, plan.Depth, plan.IsWall);
            if (actualBox is not { } actual || !ClashOpeningSizing.Covers(actual, plan.RequiredBox))
            {
                throw new ClashOpeningException("Revit создал проём меньшего габарита, чем требуется. Проверьте границы конструкции.")
                {
                    Details = $"opening {ElementIdHelper.GetRaw(created.Id)}: cut {ClashGeometryBounds.DescribeMm(actualBox)} mm, required {ClashGeometryBounds.DescribeMm(plan.RequiredBox)} mm"
                };
            }

            using var entity = new Entity(schema);
            entity.Set(ClashOpeningSearch.PairField, pairData);
            created.SetEntity(entity);
            return created.Id;
        });

        double width = plan.SizedBox.MaxX - plan.SizedBox.MinX;
        double height = plan.SizedBox.MaxY - plan.SizedBox.MinY;
        double thickness = plan.SizedBox.MaxZ - plan.SizedBox.MinZ;
        string verb = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Отверстие обновлено",
            ClashOpeningActionKind.Merge => "Отверстия объединены",
            _ => "Отверстие вырезано",
        };
        _logger.LogInformation("Clash {Clash}: opening cut {Action} succeeded: id={Id}, family={Family}, pairs={PairCount}",
            plan.Clash, plan.Action, ElementIdHelper.GetRaw(id), plan.OpeningFamily?.FamilyName ?? "Opening", plan.PairKeys.Length);
        return (id, $"{verb} (ID {ElementIdHelper.GetRaw(id)}), {FormatDimensionsMm(width, height, thickness)}.");
    }

    private static ElementId RunTransaction(Document document, string transactionName, string defaultFailureReason, Func<ElementId> body)
    {
        using var transaction = new Transaction(document, transactionName);
        if (transaction.Start() != TransactionStatus.Started)
        {
            throw new ClashOpeningException("Revit не смог начать транзакцию.");
        }

        var failures = new RollBackTaskFailures();
        using FailureHandlingOptions handling = transaction.GetFailureHandlingOptions()
            .SetFailuresPreprocessor(failures)
            .SetClearAfterRollback(true)
            .SetForcedModalHandling(true);
        transaction.SetFailureHandlingOptions(handling);

        ElementId id;
        try
        {
            id = body();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            RollBack(transaction);
            // The reason is kept for the log; the handler writes the single line for a rejection.
            throw new ClashOpeningException($"Revit не смог выполнить операцию: {ex.Message}", ex)
            {
                Details = $"transaction \"{transactionName}\" rejected by Revit"
            };
        }
        catch
        {
            RollBack(transaction);
            throw;
        }

        if (transaction.Commit() != TransactionStatus.Committed)
        {
            string reason = failures.Reason is { } text ? text : defaultFailureReason;
            throw new ClashOpeningException($"Revit отменил операцию. {reason}")
            {
                Details = $"transaction \"{transactionName}\" rolled back"
            };
        }
        return id;
    }

    private static void RollBack(Transaction transaction)
    {
        if (transaction.GetStatus() == TransactionStatus.Started)
        {
            _ = transaction.RollBack();
        }
    }

    private static Opening CreateOpeningElement(Document document, OpeningPlan plan)
    {
        double centerZ = (plan.Depth.Min + plan.Depth.Max) / 2;
        if (plan.IsWall)
        {
            var wall = (Wall)plan.Host.Element;
            XYZ corner1 = plan.Frame.OfPoint(new XYZ(plan.SizedBox.MinX, plan.SizedBox.MinY, centerZ));
            XYZ corner2 = plan.Frame.OfPoint(new XYZ(plan.SizedBox.MaxX, plan.SizedBox.MaxY, centerZ));
            return document.Create.NewOpening(wall, corner1, corner2)
                ?? throw new ClashOpeningException("Revit не смог вырезать проём в стене.");
        }

        XYZ p0 = plan.Frame.OfPoint(new XYZ(plan.SizedBox.MinX, plan.SizedBox.MinY, centerZ));
        XYZ p1 = plan.Frame.OfPoint(new XYZ(plan.SizedBox.MaxX, plan.SizedBox.MinY, centerZ));
        XYZ p2 = plan.Frame.OfPoint(new XYZ(plan.SizedBox.MaxX, plan.SizedBox.MaxY, centerZ));
        XYZ p3 = plan.Frame.OfPoint(new XYZ(plan.SizedBox.MinX, plan.SizedBox.MaxY, centerZ));

        using var profile = new CurveArray();
        using Line e0 = Line.CreateBound(p0, p1);
        using Line e1 = Line.CreateBound(p1, p2);
        using Line e2 = Line.CreateBound(p2, p3);
        using Line e3 = Line.CreateBound(p3, p0);
        profile.Append(e0);
        profile.Append(e1);
        profile.Append(e2);
        profile.Append(e3);

        return document.Create.NewOpening(plan.Host.Element, profile, true)
            ?? throw new ClashOpeningException("Revit не смог вырезать проём в перекрытии.");
    }

    private static FamilyInstance InsertTaskInstance(Document document, OpeningPlan plan, TaskUpdateContext context)
    {
        if (!context.Symbol.IsActive)
        {
            context.Symbol.Activate();
        }

        FamilyInstance task = document.Create.NewFamilyInstance(context.Placement.Point, context.Symbol, context.Level, StructuralType.NonStructural)
            ?? throw new ClashOpeningException("Revit не смог разместить выбранный тип семейства.");
        return ApplyTaskParametersAndTransform(document, task, plan, context);
    }

    private static FamilyInstance UpdateTaskInstance(Document document, FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        if (task.Symbol.Id != context.Symbol.Id)
        {
            if (!context.Symbol.IsActive)
            {
                context.Symbol.Activate();
            }
            task.Symbol = context.Symbol;
        }
        if (task.LevelId != plan.Level.Id)
        {
            Parameter? levelParam = task.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM);
            if (levelParam is { StorageType: StorageType.ElementId, IsReadOnly: false })
            {
                _ = levelParam.Set(plan.Level.Id);
            }
        }
        return ApplyTaskParametersAndTransform(document, task, plan, context);
    }

    private static FamilyInstance ApplyTaskParametersAndTransform(Document document, FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        if (!ClashOpeningSearch.IsBundledTask(task))
        {
            return ApplyGloryHoleTask(document, task, plan, context);
        }
        return ApplyBundledTask(document, task, plan, context);
    }

    // GloryHole's task families, rectangular and round: sized by their shared parameters, then moved, turned and based as
    // GloryHole places them.
    private static FamilyInstance ApplyGloryHoleTask(Document document, FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        if (plan.IsRoundTask)
        {
            // A round task is sized by «Диаметр» alone: it has no width or height.
            SetLength(task, ClashOpeningSearch.DiameterId, context.Placement.Width, "Диаметр");
        }
        else
        {
            SetLength(task, ClashOpeningSearch.WidthId, context.Placement.Width, "Ширина");
            SetLength(task, ClashOpeningSearch.HeightId, context.Placement.Height, "Высота");
        }
        SetLength(task, ClashOpeningSearch.ThicknessId, context.Placement.Thickness, "Толщина");
        document.Regenerate();

        if (task.Location is not LocationPoint location)
        {
            throw new ClashOpeningException("У выбранного семейства нет точки вставки.");
        }
        XYZ shift = context.Placement.Point - location.Point;
        if (shift.GetLength() > Tolerance)
        {
            ElementTransformUtils.MoveElement(document, task.Id, shift);
        }

        AlignFacing(document, task, plan.Host.Element, plan.Frame, context.Placement.Point);
        SetLength(task, ClashOpeningSearch.BaseLevelId, plan.Level.Elevation, "Базовый уровень");
        SetLength(task, ClashOpeningSearch.OffsetId, OffsetFromLevel(plan, context), "Смещение");
        SetLoadBearing(task, plan.Host.Element);
        document.Regenerate();
        return task;
    }

    // Wall and slab tasks share the bundled family; its depth across the host is «Толщина», so one type fits both.
    private static FamilyInstance ApplyBundledTask(Document document, FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        Box3D box = context.Box;
        bool isWall = plan.IsWall;
        ClashOpeningHostedFamily.SetLength(task, _bundledWidth, box.MaxX - box.MinX);
        ClashOpeningHostedFamily.SetLength(task, _bundledHeight, isWall ? box.MaxY - box.MinY : box.MaxZ - box.MinZ);
        ClashOpeningHostedFamily.SetLength(task, _bundledThickness, isWall ? box.MaxZ - box.MinZ : box.MaxY - box.MinY);
        document.Regenerate();
        AlignFacing(document, task, plan.Host.Element, plan.Frame, context.Placement.Point);
        document.Regenerate();

        // The insertion point inside the family is unknown, so the measured body is moved onto the target box centre.
        using Transform toOpening = plan.Frame.Inverse;
        Box3D body = ClashOpeningGeometry.MeasureTask(task, toOpening)
            ?? throw new ClashOpeningException($"У семейства «{ClashOpeningTaskFamilies.BundledName}» нет объёмного тела.");
        XYZ shift = plan.Frame.OfVector(new XYZ(
            (box.MinX + box.MaxX - body.MinX - body.MaxX) / 2,
            (box.MinY + box.MaxY - body.MinY - body.MaxY) / 2,
            (box.MinZ + box.MaxZ - body.MinZ - body.MaxZ) / 2));
        if (shift.GetLength() > Tolerance)
        {
            ElementTransformUtils.MoveElement(document, task.Id, shift);
            document.Regenerate();
        }
        return task;
    }

    private static void AlignFacing(Document document, FamilyInstance task, Element host, Transform frame, XYZ pivot)
    {
        XYZ facing = host is Wall ? frame.BasisZ : frame.BasisY;
        double angle = task.FacingOrientation.AngleOnPlaneTo(facing, XYZ.BasisZ);
        if (Math.Abs(angle) > Tolerance)
        {
            using Line axis = Line.CreateUnbound(pivot, XYZ.BasisZ);
            ElementTransformUtils.RotateElement(document, task.Id, axis, angle);
        }
    }

    private static double OffsetFromLevel(OpeningPlan plan, TaskUpdateContext context) =>
        context.Placement.Point.Z - plan.Level.ProjectElevation - plan.SlabOverhang;

    // The task is read back from the model: what Revit placed must be the plan, or the transaction is rolled back.
    // Returns the box the task opens, in the opening axes.
    private static Box3D RequirePlacedTask(FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        using Transform toOpening = plan.Frame.Inverse;
        Box3D? taskBox = ClashOpeningSearch.ReadTaskBounds(task, plan.Frame, toOpening, plan.IsWall, plan.IsRoundTask).Box;
        bool levelOk = task.LevelId == plan.Level.Id;
        // A round task is judged by its circle: with a sloped pipe the square around it is narrower than the pipe's drift.
        bool boxOk = taskBox is { } actual && BodyCovers(actual, plan);
        // The bundled family is judged by its measured body, so a wrong axis guess cannot pass as oversized; GloryHole's by its point and parameters.
        bool exactOk = plan.BundledTask
            ? taskBox is { } measured && ClashOpeningSizing.MatchesBox(measured, plan.SizedBox)
            : IsPlacedExactly(task, plan, context);
        if (!levelOk || !boxOk || !exactOk)
        {
            throw new ClashOpeningException("Задание отменено. После пересчёта проверьте тип семейства, его оси и параметры размеров.")
            {
                Details = $"task {ElementIdHelper.GetRaw(task.Id)} after placement: level={ElementIdHelper.GetRaw(task.LevelId)} (expected {ElementIdHelper.GetRaw(plan.Level.Id)}), box={ClashGeometryBounds.DescribeMm(taskBox)} mm, sized={ClashGeometryBounds.DescribeMm(plan.SizedBox)} mm, levelOk={levelOk}, coversRequired={boxOk}, placedExactly={exactOk}"
            };
        }

        Box3D? bodyBox = ClashOpeningGeometry.MeasureTask(task, toOpening);
        if (bodyBox is not { } body || !BodyCovers(body, plan))
        {
            throw new ClashOpeningException("Тело задания не покрывает требуемый габарит. Выберите семейство задания для этой конструкции.")
            {
                Details = $"task {ElementIdHelper.GetRaw(task.Id)}: body {ClashGeometryBounds.DescribeMm(bodyBox)} mm, required {ClashGeometryBounds.DescribeMm(plan.RequiredBox)} mm"
            };
        }
        return taskBox!.Value;
    }

    // GloryHole's task is where the plan put it when its point and its parameters say so: a round one by its diameter,
    // a rectangular one by its width and height; both by their thickness, level and offset.
    private static bool IsPlacedExactly(FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        if (task.Location is not LocationPoint point || point.Point.DistanceTo(context.Placement.Point) > Tolerance)
        {
            return false;
        }

        Guid sizedBy = plan.IsRoundTask ? ClashOpeningSearch.DiameterId : ClashOpeningSearch.WidthId;
        bool sized = Math.Abs(ClashOpeningSearch.ReadLength(task, sizedBy) - context.Placement.Width) <= Tolerance
            && (plan.IsRoundTask || Math.Abs(ClashOpeningSearch.ReadLength(task, ClashOpeningSearch.HeightId) - context.Placement.Height) <= Tolerance)
            && Math.Abs(ClashOpeningSearch.ReadLength(task, ClashOpeningSearch.ThicknessId) - context.Placement.Thickness) <= Tolerance;
        return sized
            && Math.Abs(ClashOpeningSearch.ReadLength(task, ClashOpeningSearch.BaseLevelId) - plan.Level.Elevation) <= Tolerance
            && Math.Abs(ClashOpeningSearch.ReadLength(task, ClashOpeningSearch.OffsetId) - OffsetFromLevel(plan, context)) <= Tolerance;
    }

    // The bounding box of a cylinder is the square around its circle, so a round task is judged by that circle.
    private static bool BodyCovers(Box3D body, OpeningPlan plan) =>
        plan.IsRoundTask
            ? ClashOpeningSizing.CircleCoversClash(body, plan.RequiredBox, plan.LonePipeDrift)
            : ClashOpeningSizing.Covers(body, plan.RequiredBox);

    /// <summary>The bundled task family when the plugin ships it or the model has it (symbols empty until it is loaded on execution), otherwise GloryHole.</summary>
    private static SymbolChoice LoadSymbols(Document document, bool isWall)
    {
        string bundledName = ClashOpeningTaskFamilies.BundledName;
        if (ClashOpeningFamilies.FindFamily(document, bundledName) is { } bundled)
        {
            return new SymbolChoice(SymbolsOf(document, bundled), true, null);
        }
        return ClashOpeningFamilies.IsBundled(bundledName)
            ? new SymbolChoice([], true, null)
            : new SymbolChoice(LoadGloryHoleSymbols(document, isWall), false, null);
    }

    // GloryHole's rectangular task family: not bundled, the model must already have it; used when the bundled one is unavailable (before Revit 2023).
    private static FamilySymbol[] LoadGloryHoleSymbols(Document document, bool isWall)
    {
        string familyName = ClashOpeningTaskFamilies.LegacyName(isWall);
        using var collector = new FilteredElementCollector(document);
        List<FamilySymbol> genericModels = collector
            .OfClass(typeof(FamilySymbol))
            .OfCategory(BuiltInCategory.OST_GenericModel)
            .Cast<FamilySymbol>()
            .ToList();
        return [.. genericModels
            .Where(symbol => symbol.FamilyName == familyName && symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased)
            .OrderBy(symbol => symbol.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static FamilySymbol[] SymbolsOf(Document document, Family family) =>
        [.. family.GetFamilySymbolIds()
            .Select(id => id.ToElement<FamilySymbol>(document)!)
            .OrderBy(symbol => symbol.Name, StringComparer.CurrentCultureIgnoreCase)];

    private static FamilySymbol LoadBundledTaskSymbol(Document document, string? preferredName)
    {
        Family family = ClashOpeningFamilies.EnsureLoaded(document, ClashOpeningTaskFamilies.BundledName)
            ?? throw new ClashOpeningException($"Загрузите семейство задания «{ClashOpeningTaskFamilies.BundledName}».");
        FamilySymbol[] symbols = SymbolsOf(document, family);
        return symbols.FirstOrDefault(symbol => symbol.Name == preferredName) ?? symbols[0];
    }

    private static FamilySymbol? ResolveSelectedSymbol(FamilySymbol[] symbols, bool isWall, ClashOpeningServiceKind serviceKind, ClashOpeningElement source, ClashOpeningSettings settings)
    {
        if (symbols.Length == 0)
        {
            return null;
        }

        string? systemName = source.Element.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString();
        string[] symbolNames = symbols.Select(symbol => symbol.Name).ToArray();
        var context = new ClashOpeningSymbolContext(
            settings.GetPreferredSymbolName(isWall),
            serviceKind,
            source.Element.Document.Title,
            systemName);
        string? chosenName = ClashOpeningSymbolSelector.Select(symbolNames, context);
        return chosenName is null
            ? symbols[0]
            : symbols.FirstOrDefault(symbol => string.Equals(symbol.Name, chosenName, StringComparison.OrdinalIgnoreCase)) ?? symbols[0];
    }

    private static Level ResolveLevel(Document document, ClashOpeningElement host)
    {
        if (host.Element.LevelId.ToElement<Level>(host.Element.Document) is not { } sourceLevel)
        {
            throw new ClashOpeningException("Не удалось определить базовый уровень конструкции.");
        }
        if (host.ToProject is not { } transform)
        {
            return sourceLevel;
        }

        var sourceElev = new XYZ(0, 0, sourceLevel.ProjectElevation);
        double linkedElevation = transform.OfPoint(sourceElev).Z;
        using var collector = new FilteredElementCollector(document);
        return collector.OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(level => Math.Abs(level.ProjectElevation - linkedElevation))
            .ThenBy(level => !string.Equals(level.Name, sourceLevel.Name, StringComparison.OrdinalIgnoreCase))
            .ThenBy(level => level.ProjectElevation)
            .FirstOrDefault() ?? throw new ClashOpeningException("В активном проекте нет уровня для задания.");
    }

    private static void SetLength(FamilyInstance task, Guid id, double value, string label)
    {
        Parameter? parameter = task.get_Parameter(id);
        if (parameter is not { StorageType: StorageType.Double, IsReadOnly: false })
        {
            throw new ClashOpeningException($"В семействе требуется редактируемый общий параметр «{label}» GloryHole.");
        }
        _ = parameter.Set(value);
    }

    private static void SetLoadBearing(FamilyInstance task, Element host)
    {
        Parameter? bearing = task.get_Parameter(ClashOpeningSearch.LoadBearingId);
        if (bearing is { StorageType: StorageType.Integer, IsReadOnly: false })
        {
            BuiltInParameter structural = host is Wall ? BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT : BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL;
            _ = bearing.Set(host.get_Parameter(structural)?.AsInteger() == 1 ? 1 : 0);
        }
    }

    private static string FormatDimensionsMm(double widthFeet, double heightFeet, double thicknessFeet)
    {
        double widthMm = UnitManager.FootToMm(widthFeet, 1);
        double heightMm = UnitManager.FootToMm(heightFeet, 1);
        double thicknessMm = UnitManager.FootToMm(thicknessFeet, 1);
        return string.Format(CultureInfo.InvariantCulture, "{0:0.#} × {1:0.#} × {2:0.#} мм", widthMm, heightMm, thicknessMm);
    }

    private sealed class RollBackTaskFailures : IFailuresPreprocessor
    {
        public string? Reason { get; private set; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failures)
        {
            foreach (FailureMessageAccessor message in failures.GetFailureMessages())
            {
                FailureDefinitionId id = message.GetFailureDefinitionId();
                if (message.GetSeverity() >= FailureSeverity.Error
                    || id == BuiltInFailures.OverlapFailures.DuplicateInstances
                    || id == BuiltInFailures.PerformanceFailures.DuplicateInstances)
                {
                    Reason = message.GetDescriptionText();
                    return FailureProcessingResult.ProceedWithRollBack;
                }
            }
            return FailureProcessingResult.Continue;
        }
    }
}
