using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Globalization;
using Candidate = ClashWorksModule.Core.ClashOpeningDecision.Candidate<Autodesk.Revit.DB.Element>;
using Taken = ClashWorksModule.Core.ClashOpeningDecision.Taken<ClashWorksModule.Revit.LinkedTask>;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningPreview(
    ClashIssue Issue,
    bool IsWall,
    string SummaryText,
    string ButtonLabel,
    bool CanExecute,
    string[] AvailableSymbols,
    OverlaySegment[] PreviewSegments,
    ClashMessageSeverity Severity = ClashMessageSeverity.Info,
    ClashPreviewKind Kind = ClashPreviewKind.Placement)
{
    /// <summary>The rules forbid an opening here: the clash goes to «Активн.».</summary>
    public bool Forbidden { get; init; }
    public bool AllLayersClear { get; init; }
}

internal sealed record ClashOpeningExecutionResult(bool Succeeded, string Message, ClashOpeningPreview? UpdatedPreview, bool ResolveNow = false, ElementId? ElementId = null)
{
    /// <summary>The model no longer has the clashing volume; a placed task leaves it.</summary>
    public bool IntersectionRemoved { get; init; }
}

/// <summary>What fixing one clash did to the model, for the press and the auto-fix alike.</summary>
internal sealed record ClashFixResult(
    ClashFixOutcome Outcome,
    string Message,
    ElementId? ElementId = null,
    bool NoIntersection = false,
    bool RequiresClearCheck = false,
    bool Abort = false,
    bool Forbidden = false)
{
    public static ClashFixResult Skipped(string reason) => new(ClashFixOutcome.Skipped, reason);
}

/// <summary>One clash whose task or opening is previewed.</summary>
internal sealed record OpeningPreviewRequest(
    Document Document,
    ClashIssue Issue,
    ClashOpeningElement First,
    ClashOpeningElement Second,
    ClashOpeningSettings Settings,
    PreExtractedClashSolids? PreExtracted = null,
    bool? AllLayersClear = null);

/// <summary>One plan: the clashes it serves and what they need. <paramref name="Clash"/> names the request in the log.</summary>
internal sealed record OpeningPlanRequest(
    Document Document,
    IReadOnlyList<(ClashOpeningElement First, ClashOpeningElement Second)> Pairs,
    ClashOpeningSettings Settings,
    string Clash,
    PreExtractedClashSolids? PreExtracted = null);

internal static class ClashOpeningTask
{
    private sealed record ResolvedPair(ClashOpeningElement Host, ClashOpeningElement Source, ClashOpeningServiceKind Kind)
    {
        public string Key => ClashOpeningSearch.PairKey(Source, Host);
        public bool HostIsFloor => Host.Element is Floor;
        public bool IsRun => Source.Element is MEPCurve;
    }

    // What every step of one plan works with. The frame belongs to the plan once it is built.
    private sealed record PlanScope(Document Document, string Clash, ClashOpeningMode Mode, Transform Frame, ResolvedPair Primary)
    {
        public bool IsWall => Primary.Host.Element is Wall;
    }

    // What the clashes are measured against and in: the host's solids and depth, the opening axes, and what the zoom already extracted.
    private sealed record HostContext(
        Transform Frame,
        (double Min, double Max) Depth,
        double OverhangFeet,
        IReadOnlyList<Solid> Solids,
        bool Cached,
        PreExtractedClashSolids? PreExtracted)
    {
        // What is already cut in the host: a service runs through it without meeting the host.
        public Box3D[]? OwnOpenings { get; init; }
    }

    // The host and the clashes, measured in the opening axes. The extracted host solids are disposed once the plan is built.
    private sealed record PlanMeasurements(
        HostContext Host,
        Box3D? HostBox,
        Box3D Required,
        Taken[] Clashes,
        ClashOpeningServiceKind[] Kinds,
        string[] PairKeys,
        double ClearanceFeet,
        string[] UnloadedLinks,
        ExtractedElementGeometry? ExtractedHost)
    {
        public Box3D[] Bodies { get; } = [.. Clashes.Select(clash => clash.Body)];
    }

    // The types the bundled task family offers, by name, and the one the plan chose.
    // The family is loaded on execution, so until then the plan knows its types from the file only.
    private sealed record SymbolChoice(string[] TypeNames, string? SelectedName)
    {
        public static readonly SymbolChoice None = new([], null);
    }

    // What the plan selected and what is done with it.
    private sealed record PlanDecision(
        Candidate? Match,
        ClashOpeningDecision.Resolution Resolution,
        SymbolChoice Symbols,
        HostedOpeningFamily? OpeningFamily,
        LinkedPlan? Linked,
        Element[] Absorbed,
        string[] EndingInside);

    private readonly record struct ZoneSeed(Taken[] Bodies, HashSet<string> Keys);

    // What a link's tasks do to the plan, the one named in the preview, and what is said about them.
    private sealed record LinkedPlan(ClashOpeningDecision.LinkedRole Role, long Id, string Note)
    {
        public bool Blocks => Role == ClashOpeningDecision.LinkedRole.Blocks;

        // Nothing of ours is placed: the link's tasks stand, or forbid placing.
        public bool ReplacesOurs => Blocks || Role == ClashOpeningDecision.LinkedRole.Stands;
    }

    private sealed record OpeningPlan(
        ClashOpeningElement Host,
        ClashOpeningMode Mode,
        ClashOpeningActionKind Action,
        bool IsWall,
        Transform Frame,
        (double Min, double Max) Depth,
        Level Level,
        double OverhangFeet,
        double ClearanceFeet,
        Box3D RequiredBox,
        Box3D SizedBox,
        string[] PairKeys,
        SymbolChoice Symbols,
        Element? ExistingElement,
        Element[] Absorbed,
        string? Warning,
        HostedOpeningFamily? OpeningFamily,
        LinkedPlan? Linked,
        string Clash,
        bool ExpandsForPipes) : IDisposable
    {
        /// <summary>The link's tasks that stand instead of ours or forbid placing; null when the plan is ours to apply.</summary>
        public LinkedPlan? LinkedInstead => Linked is { ReplacesOurs: true } ? Linked : null;

        /// <summary>Our task or opening that already fits; null when it must be placed or changed.</summary>
        public Element? CurrentElement => Action == ClashOpeningActionKind.AlreadyCurrent ? ExistingElement : null;

        public bool PlacesNothing => LinkedInstead is not null || CurrentElement is not null;

        public void Dispose() => Frame.Dispose();
    }

    // What placing or updating a task works with: its type and level, the insertion point, and the box the task must open.
    private sealed record TaskUpdateContext(FamilySymbol Symbol, Level Level, XYZ Point, Box3D Box);

    private const double Tolerance = ClashOpeningSizing.Tolerance;

    // Thin partitions and finishes are cut on site without a task.
    // A task in a wall or slab reaches 100 mm beyond each face of its host.
    private const double OverhangMm = 100;

    private const string NotAnOpeningPair = "Нужна стена или плита и труба, воздуховод, оборудование или задание.";

    private const string ModelChanged = "Модель изменилась. Нажмите ещё раз.";

    // The task family shipped in the plugin's Families folder: one family for walls and slabs, loaded on placement.
    internal const string TaskFamilyName = "Задание на отверстие";

    private static readonly string TaskFamilyMissing =
        $"Не найдено «{TaskFamilyName}» в папке Families плагина.";

    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningTask));

    // shortcut: axes confirmed on one wall placement only (width along the family's facing, height up, «Толщина» along its hand); the measured body is checked against the required box, so a wrong guess rolls back instead of misplacing — recheck on a slab.
    private static readonly string[] _bundledWidth = ["Ширина проема"];
    private static readonly string[] _bundledHeight = ["Высота проема"];
    private static readonly string[] _bundledThickness = ["Толщина"];

    public static ClashOpeningPreview? TryBuildPreview(OpeningPreviewRequest request)
    {
        bool wallPair = ClashWallJoinTask.CanFix(request.First, request.Second);
        bool openingPair = !wallPair && IsOpeningPair(request.First.Element, request.Second.Element);
        string? blocker = null;
        // A zoom already compared the solids. Check the report rows before planning a fix that may be inapplicable.
        bool? intersects = request.PreExtracted?.HasSolidIntersection;
        bool checkFirst = intersects == false || (intersects is null && !wallPair && !openingPair);
        if (request.AllLayersClear == true || (checkFirst && CheckLayers()))
        {
            return ClearPreview(request, wallPair);
        }
        if (wallPair)
        {
            var (preview, noIntersection) = ClashWallJoinTask.BuildPreview(request);
            if (!noIntersection)
            {
                return preview;
            }
            if (CheckLayers())
            {
                return ClearPreview(request, wallPair);
            }
            return preview with { SummaryText = blocker ?? preview.SummaryText, Severity = ClashMessageSeverity.Error };
        }
        if (!openingPair)
        {
            return null;
        }

        try
        {
            var planRequest = new OpeningPlanRequest(
                request.Document, [(request.First, request.Second)], request.Settings, request.Issue.Name, request.PreExtracted);
            using OpeningPlan plan = BuildPlan(planRequest);
            return ToPreview(request.Issue, plan);
        }
        catch (ClashOpeningException ex)
        {
            if (ex.NoIntersection || request.PreExtracted is null)
            {
                if (CheckLayers())
                {
                    return ClearPreview(request, wallPair);
                }
                if (ex.NoIntersection && blocker is not null)
                {
                    return UnavailablePreview(request, blocker);
                }
            }
            _logger.LogWarning(ex, "Clash {Clash}: opening preview unavailable: {Reason}", request.Issue.Name, ex.Message);
            return UnavailablePreview(request, ex.Message, ex.Forbidden);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // The clash is still shown and zoomed when only its opening cannot be calculated.
            _logger.LogError(ex, "Clash {Clash}: opening preview failed", request.Issue.Name);
            return UnavailablePreview(request, "Отверстие не рассчитано. См. журнал.");
        }

        bool CheckLayers()
        {
            if (request.AllLayersClear == false)
            {
                return false;
            }
            blocker ??= ClashFocusHandler.ResolutionBlocker(request.Document, request.Issue);
            return blocker is null;
        }
    }

    private static ClashOpeningPreview ClearPreview(OpeningPreviewRequest request, bool wallPair)
    {
        const string message = "Чисто! Пересечения нет.";
        if (wallPair)
        {
            var preview = ClashWallJoinTask.Preview(request.Issue, message, canExecute: false, ClashMessageSeverity.Success);
            return preview with { AllLayersClear = true };
        }
        string label = ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, request.Settings.LocalHostMode);
        return new ClashOpeningPreview(request.Issue, false, message, label, false, [], [], ClashMessageSeverity.Success)
            { AllLayersClear = true };
    }

    private static bool IsOpeningPair(Element first, Element second) =>
        (first is Wall or Floor && ClashOpeningGeometry.TryGetServiceKind(second, out _))
        || (second is Wall or Floor && ClashOpeningGeometry.TryGetServiceKind(first, out _));

    private static (ClashOpeningElement Host, ClashOpeningElement Service) HostFirst(ClashOpeningElement first, ClashOpeningElement second) =>
        first.Element is Wall or Floor ? (first, second) : (second, first);

    private static ClashOpeningPreview UnavailablePreview(OpeningPreviewRequest request, string message, bool forbidden = false)
    {
        (ClashOpeningElement host, _) = HostFirst(request.First, request.Second);
        bool isWall = host.Element is Wall;
        ClashOpeningMode mode = request.Settings.ResolveMode(host.Link is null);
        string[] symbolNames = mode == ClashOpeningMode.Task ? LoadSymbols(request.Document)?.TypeNames ?? [] : [];
        return new ClashOpeningPreview(
            request.Issue,
            isWall,
            message,
            ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, mode),
            CanExecute: false,
            symbolNames,
            [],
            Severity: ClashMessageSeverity.Error)
        {
            Forbidden = forbidden,
        };
    }

    /// <param name="resolveOnly">
    /// The button promised nothing but the report entry, for a task or opening that was in place. If it has moved or gone
    /// since, nothing is placed in its stead.
    /// </param>
    public static ClashOpeningExecutionResult Execute(UIDocument uiDocument, OpeningPlanRequest request, ClashIssue? singleIssue, bool resolveOnly)
    {
        Document document = uiDocument.Document;
        if (singleIssue is not null && ClashWallJoinTask.CanFix(request.Pairs[0].First, request.Pairs[0].Second))
        {
            return ClashWallJoinTask.ExecuteSingle(uiDocument, request, singleIssue);
        }

        using OpeningPlan plan = BuildPlan(request);

        bool blocked = plan.Linked is { Blocks: true };
        // The press does only what the button promised; several clashes at once promised nothing.
        bool changed = resolveOnly ? !plan.PlacesNothing : plan.PlacesNothing && singleIssue is not null;
        if (!blocked && changed)
        {
            string existingText = plan.ExistingElement is { } existing
                ? ElementIdHelper.GetRaw(existing.Id).ToString(CultureInfo.InvariantCulture)
                : "none";
            _logger.LogWarning(
                "Clash {Clash}: {Mode} press aborted because model changed (resolveOnly={ResolveOnly}, action={Action}, existing={Existing})",
                request.Clash,
                plan.Mode,
                resolveOnly,
                plan.Action,
                existingText);
            return new ClashOpeningExecutionResult(false, ModelChanged, singleIssue is null ? null : ToPreview(singleIssue, plan));
        }

        ClashFixResult applied = ApplyPlan(document, plan);
        bool succeeded = applied.Outcome != ClashFixOutcome.Skipped;
        bool placed = succeeded && applied.Outcome != ClashFixOutcome.AlreadyCurrent;
        if (applied.ElementId is { } id)
        {
            uiDocument.Selection.SetElementIds([id]);
            uiDocument.RefreshActiveView();
        }

        long? placedId = placed && applied.ElementId is { } newId ? ElementIdHelper.GetRaw(newId) : null;
        ClashOpeningPreview? updatedPreview = singleIssue is null ? null : ToPreview(singleIssue, plan, placedId);
        // With nothing placed, the press itself resolves the clash.
        return new ClashOpeningExecutionResult(succeeded, applied.Message, updatedPreview, ResolveNow: succeeded && resolveOnly, ElementId: applied.ElementId)
        {
            IntersectionRemoved = placed && plan.Mode == ClashOpeningMode.Opening,
        };
    }

    public static ClashFixResult ExecuteAutoFix(
        Document document,
        OpeningPlanRequest request,
        ClashWallGroupSettings? wallGroupSettings,
        ClashIssue issue)
    {
        if (request.Pairs.Count != 1)
        {
            return ClashFixResult.Skipped("Выберите одну коллизию.");
        }

        (ClashOpeningElement first, ClashOpeningElement second) = request.Pairs[0];
        if (ClashWallJoinTask.CanFix(first, second))
        {
            var wallFix = new ClashWallFixRequest(document, first, second, wallGroupSettings, request.Settings.Sanitize(), request.Clash) { ElementType = issue.ElementTypeName };
            return ClashWallJoinTask.Execute(wallFix);
        }

        if (!IsOpeningPair(first.Element, second.Element))
        {
            return ClashFixResult.Skipped(NotAnOpeningPair);
        }

        (ClashOpeningElement host, ClashOpeningElement service) = HostFirst(first, second);
        ClashHostKind hostKind = host.Link is not null
            ? ClashHostKind.None
            : host.Element switch
            {
                Wall { WallType.Kind: WallKind.Basic } => ClashHostKind.Wall,
                Floor => ClashHostKind.Floor,
                _ => ClashHostKind.None,
            };
        if (hostKind == ClashHostKind.None)
        {
            return ClashFixResult.Skipped("Нужна стена или перекрытие этой модели.");
        }
        if (wallGroupSettings is not null && !ClashWallScanHandler.IsCut(wallGroupSettings, hostKind, host.Element, service, issue.ElementTypeName,
                // With a row of the service itself, the reported type is the service's and must still match.
                reportNamedLayer: service.FromLayer && issue.ServiceRow is null))
        {
            return ClashFixResult.Skipped("Не в группе «Авто».");
        }

        OpeningPlan plan;
        try
        {
            plan = BuildPlan(request);
        }
        catch (ClashOpeningException ex)
        {
            _logger.LogWarning(ex, "Clash {Clash}: auto-fix skipped: {Reason}", request.Clash, ex.Message);
            return new ClashFixResult(ClashFixOutcome.Skipped, ex.Message,
                NoIntersection: ex.NoIntersection,
                Forbidden: ex.Forbidden);
        }

        using (plan)
        {
            return ApplyPlan(document, plan);
        }
    }

    // The only place that applies a plan, for the press and the auto-fix alike.
    private static ClashFixResult ApplyPlan(Document document, OpeningPlan plan)
    {
        // A link is read-only: its tasks are reported or refused, never replaced by ours.
        if (plan.LinkedInstead is { } linked)
        {
            return new ClashFixResult(
                linked.Blocks ? ClashFixOutcome.Skipped : ClashFixOutcome.AlreadyCurrent,
                linked.Note);
        }

        if (plan.CurrentElement is { } current)
        {
            _logger.LogInformation(
                "Clash {Clash}: opening {Mode} already current: id={Id}, host={HostId}",
                plan.Clash,
                plan.Mode,
                ElementIdHelper.GetRaw(current.Id),
                ElementIdHelper.GetRaw(plan.Host.Element.Id));
            string noun = plan.Mode == ClashOpeningMode.Opening ? "Отверстие" : "Задание";
            return new ClashFixResult(
                ClashFixOutcome.AlreadyCurrent,
                $"{noun} уже на месте (ID {ElementIdHelper.GetRaw(current.Id)}).",
                current.Id);
        }

        (ElementId id, string message) = plan.Mode == ClashOpeningMode.Opening
            ? ExecuteOpening(document, plan)
            : ExecuteTask(document, plan);

        ClashFixOutcome outcome = plan.Action switch
        {
            ClashOpeningActionKind.Update => ClashFixOutcome.Updated,
            ClashOpeningActionKind.Merge => ClashFixOutcome.Merged,
            _ => ClashFixOutcome.Created,
        };
        return new ClashFixResult(outcome, message, id);
    }

    private static OpeningPlan BuildPlan(OpeningPlanRequest request)
    {
        if (request.Pairs.Count == 0)
        {
            throw new ClashOpeningException("Выберите коллизии.");
        }

        ClashOpeningSettings settings = request.Settings.Sanitize();
        List<ResolvedPair> pairs = ResolvePairs(request.Pairs);
        ResolvedPair primary = pairs[0];
        ClashOpeningMode mode = settings.ResolveMode(primary.Host.Link is null);
        if (pairs.Any(pair => pair.Source.BlockingPipes is not null))
        {
            if (request.Pairs.Count != 1 || mode != ClashOpeningMode.Opening || primary.Source.BlockingPipes is not { } pipes)
            {
                throw new ClashOpeningException("Выберите одну коллизию и режим «Отверстие».");
            }
            pairs = [.. pipes.Select(pipe => primary with { Source = primary.Source with { Element = pipe } })];
        }
        if (mode == ClashOpeningMode.Opening && primary.Host.Element is Wall { WallType.Kind: not WallKind.Basic })
        {
            throw new ClashOpeningException("Не базовая стена: выберите «Задание».");
        }

        SymbolChoice? choice = mode == ClashOpeningMode.Task ? LoadSymbols(request.Document) : SymbolChoice.None;
        if (choice is null)
        {
            throw new ClashOpeningException(TaskFamilyMissing);
        }

        Transform frame = ClashOpeningGeometry.CreateFrame(primary.Host, primary.Source);
        var scope = new PlanScope(request.Document, request.Clash, mode, frame, primary);
        PlanMeasurements? measured = null;
        try
        {
            measured = Measure(scope, request, pairs, settings);
            Level level = ResolveLevel(request.Document, primary.Host);
            PlanDecision decision = Decide(scope, measured, settings, level, choice);
            ClashOpeningDecision.Resolution resolution = decision.Resolution;
            if (primary.Source.BlockingPipes is not null && resolution.Action == ClashOpeningActionKind.AlreadyCurrent)
            {
                throw new ClashOpeningException("Проём уже покрывает трубы. Проверьте перед сменой статуса.");
            }
            if (primary.Source.BlockingPipes is not null && (decision.Match?.Box is not { } original
                || !ClashOpeningSizing.Covers(resolution.Sized, original)))
            {
                throw new ClashOpeningException("Проём не сохранён.");
            }
            // What is already in place cuts nothing new: neither its category nor its size is judged.
            bool placesNew = resolution.Action != ClashOpeningActionKind.AlreadyCurrent && decision.Linked is not { ReplacesOurs: true };
            ClashOpeningFacts[] clashes =
                [.. pairs.Select((pair, index) => new ClashOpeningFacts(pair.Kind, measured.Bodies[index], measured.Host.Depth, pair.IsRun))];
            var planFacts = new ClashOpeningPlanFacts(mode, clashes, resolution.Sized, placesNew, scope.IsWall,
                () => ClashOpeningGeometry.MeasureHostEdges(primary.Host, frame));
            ClashOpeningRefusal? planRefusal = ClashOpeningRules.RefusePlan(planFacts, settings, UnitManager.MmToFoot(1));
            if (planRefusal is not null)
            {
                throw new ClashOpeningException(planRefusal);
            }

            string levelText = FormattableString.Invariant($"{level.Name} ({UnitManager.FootToWholeMm(level.ProjectElevation):0} mm)");
            // One line per plan, preview included: it answers why the button offers what it does.
            _logger.LogInformation(
                "Clash {Clash}: opening plan: mode={Mode}, host={HostId}, source={SourceId}, pairs={Pairs}, level={Level}, required={Required}, existing={Existing}, action={Action}, sized={Sized} (mm), link={Link}, absorbed=[{Absorbed}]",
                scope.Clash, mode, ElementIdHelper.GetRaw(primary.Host.Element.Id), ElementIdHelper.GetRaw(primary.Source.Element.Id),
                pairs.Count, levelText,
                ClashGeometryBounds.DescribeMm(resolution.EffectiveRequired), ClashOpeningSearch.Describe(decision.Match),
                resolution.Action, ClashGeometryBounds.DescribeMm(resolution.Sized), decision.Linked, DescribeIds(decision.Absorbed));
            return new OpeningPlan(
                primary.Host,
                mode,
                resolution.Action,
                scope.IsWall,
                frame,
                measured.Host.Depth,
                level,
                measured.Host.OverhangFeet,
                measured.ClearanceFeet,
                resolution.EffectiveRequired,
                resolution.Sized,
                measured.PairKeys,
                decision.Symbols,
                decision.Match?.Element,
                decision.Absorbed,
                DescribeWarnings(measured, decision, settings.MergeGapMm),
                decision.OpeningFamily,
                decision.Linked,
                scope.Clash,
                primary.Source.BlockingPipes is not null);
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

    // What the preview warns about. Where the link's tasks stand, nothing of ours is placed and none of it matters.
    private static string? DescribeWarnings(PlanMeasurements measured, PlanDecision decision, double maxExcessMm)
    {
        if (decision.Linked is { ReplacesOurs: true })
        {
            return null;
        }
        string? oversized = decision.Resolution.LeftOversized
            ? $"Размер не уменьшается: избыток больше {maxExcessMm:0.#} мм."
            : null;
        string? unloaded = measured.UnloadedLinks.Length > 0 && (decision.Match is not null || decision.Absorbed.Length > 0)
            ? $"Не загружены связи секции: {string.Join(", ", measured.UnloadedLinks)}. Размер не уменьшается."
            : null;
        string? endingInside = decision.EndingInside.Length > 0
            ? $"Не насквозь: ID {string.Join(", ", decision.EndingInside)}."
            : null;
        string?[] notes = [endingInside, oversized, unloaded, ClashOpeningGeometry.CheckHostBoundsWarning(measured.HostBox, decision.Resolution.Sized)];
        string text = string.Join(" ", notes.Where(note => note is not null));
        return text.Length > 0 ? text : null;
    }

    private static List<ResolvedPair> ResolvePairs(IReadOnlyList<(ClashOpeningElement First, ClashOpeningElement Second)> pairs)
    {
        var resolved = new List<ResolvedPair>(pairs.Count);
        var seenPairs = new HashSet<string>(StringComparer.Ordinal);
        foreach ((ClashOpeningElement first, ClashOpeningElement second) in pairs)
        {
            (ClashOpeningElement host, ClashOpeningElement source) = HostFirst(first, second);
            if (host.Element is not (Wall or Floor) || !ClashOpeningGeometry.TryGetServiceKind(source.Element, out ClashOpeningServiceKind kind))
            {
                throw new ClashOpeningException(NotAnOpeningPair);
            }
            if (resolved.Count > 0 && !string.Equals(resolved[0].Host.Key, host.Key, StringComparison.Ordinal))
            {
                throw new ClashOpeningException("Выберите коллизии одной стены или плиты.");
            }
            if (seenPairs.Add(ClashOpeningSearch.PairKey(source, host)))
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
        if (depth.Max - depth.Min < UnitManager.MmToFoot(settings.MinHostThicknessMm) - Tolerance)
        {
            throw new ClashOpeningException($"Толщина меньше {settings.MinHostThicknessMm} мм — отверстие не нужно.");
        }
        double overhangFeet = scope.Mode == ClashOpeningMode.Task ? UnitManager.MmToFoot(OverhangMm) : 0;

        ExtractedElementGeometry? extracted = null;
        IReadOnlyList<Solid> hostSolids;
        bool hostCached = false;
        if (scope.Primary.Source.PointGeometry is { Host: var local })
        {
            ClashOpeningGeometry.RequireValidSolids(local.Solids, local.Meshes.Count != 0);
            hostSolids = local.Solids;
            hostCached = true;
        }
        else if (request.PreExtracted is { } preExtracted && preExtracted.TryGet(scope.Primary.Host.Element, out IReadOnlyList<Solid> cached, out bool cachedHasMeshes))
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
            var host = new HostContext(scope.Frame, depth, overhangFeet, hostSolids, hostCached, request.PreExtracted)
            {
                OwnOpenings = scope.Mode == ClashOpeningMode.Opening && scope.Primary.Source.BlockingPipes is null
                    ? ClashOpeningSearch.ReadOwnOpenings(scope.Document, scope.Primary.Host.Key, scope.Frame, depth, scope.IsWall)
                    : null,
            };
            (Taken[] clashes, double maxClearanceMm) = MeasureClashes(pairs, settings, host);
            using Transform toOpening = scope.Frame.Inverse;
            return new PlanMeasurements(
                host,
                ClashGeometryBounds.MeasureSolids(hostSolids, toOpening),
                ClashOpeningDecision.Union(clashes.Select(clash => clash.Cleared)),
                clashes,
                [.. pairs.Select(pair => pair.Kind)],
                [.. pairs.Select(pair => pair.Key)],
                UnitManager.MmToFoot(maxClearanceMm),
                [.. LinkHelper.FindSectionLinks(scope.Document).Where(link => !link.IsLoaded).Select(link => link.TypeName ?? link.Name)],
                hostCached ? null : extracted);
        }
        catch
        {
            extracted?.Dispose();
            throw;
        }
    }

    // The bodies of the clashes and the largest clearance among them.
    private static (Taken[] Clashes, double MaxClearanceMm) MeasureClashes(List<ResolvedPair> pairs, ClashOpeningSettings settings, HostContext host)
    {
        double maxClearanceMm = 0;
        List<Taken> clashes = [];
        foreach (ResolvedPair pair in pairs)
        {
            // A Boolean at the opening edge can fail. Measure the section between slab faces instead.
            Box3D body = pair.Source.BlockingPipes is null
                ? ClashOpeningGeometry.MeasureSource(pair.Source, SourceContext(pair, host))
                : MeasureSection(pair, host)
                    ?? throw new ClashOpeningException("Мешающая труба не измерена.");
            // After the measurement, so a clash that is gone still reports no intersection.
            double[]? serviceAxesZ = ServiceAxesZ(pair);
            bool isBox = pair.Kind != ClashOpeningServiceKind.Task || ClashOpeningSearch.TryMeasureLinkedTask(pair.Source, host.Frame, primaryOptionOnly: false) is not null;
            var clash = new ClashOpeningFacts(pair.Kind, body, host.Depth, pair.IsRun, pair.HostIsFloor, serviceAxesZ, isBox);
            ClashOpeningRefusal? clashRefusal = ClashOpeningRules.RefuseClash(clash, settings, UnitManager.MmToFoot(1));
            if (clashRefusal is not null)
            {
                // Written here: the preview, the press and the auto-fix report the message without the measurements.
                _logger.LogInformation("Refused {Kind} {Source} in host {Host}: body={Body}, host depth={Min}..{Max} (mm): {Reason}",
                    pair.Kind, ElementIdHelper.GetRaw(pair.Source.Element.Id), ElementIdHelper.GetRaw(pair.Host.Element.Id),
                    ClashGeometryBounds.DescribeMm(body), UnitManager.FootToWholeMm(host.Depth.Min),
                    UnitManager.FootToWholeMm(host.Depth.Max), clashRefusal.Message);
                throw new ClashOpeningException(clashRefusal);
            }
            double clearanceMm = settings.GetClearanceMm(pair.Kind);
            clashes.Add(Take(pair, body, clearanceMm, host));
            maxClearanceMm = Math.Max(maxClearanceMm, clearanceMm);
        }
        return ([.. clashes], maxClearanceMm);
    }

    private static bool StopsShort(ResolvedPair pair, Box3D body, HostContext host) =>
        ClashOpeningDecision.StopsShort(pair.Kind, pair.IsRun, body, host.Depth, UnitManager.MmToFoot(1));

    // Read on a floor only, where a run along the slab matters.
    private static double[]? ServiceAxesZ(ResolvedPair pair) =>
        ClashOpeningRules.CanLieAlongSlab(pair.Kind, pair.HostIsFloor)
            ? [.. pair.Source.ServiceDirections().Select(direction => direction.Z)]
            : null;

    private static bool LiesAlongSlab(ResolvedPair pair) =>
        ClashOpeningRules.LiesAlongSlab(pair.Kind, pair.HostIsFloor, ServiceAxesZ(pair));

    // The tasks or openings the centre line of a straight run cuts in the opening plane; none for a fitting.
    // shortcut: a run that only grazes one with its side is not counted; widen the box by its radius if that matters.
    private static Box3D[] CrossedByRun(ResolvedPair pair, Box3D[] boxes, Transform frame, (double Min, double Max) depth)
    {
        if (pair.Source.Element is not MEPCurve { Location: LocationCurve { Curve: Line line } })
        {
            return [];
        }
        using Transform toOpening = frame.Inverse;
        XYZ from = Place(line.GetEndPoint(0));
        XYZ to = Place(line.GetEndPoint(1));
        (double X, double Y, double Z) start = (from.X, from.Y, from.Z);
        (double X, double Y, double Z) end = (to.X, to.Y, to.Z);
        return [.. boxes.Where(box => ClashOpeningDecision.SegmentCrosses(box with { MinZ = depth.Min, MaxZ = depth.Max }, start, end))];

        XYZ Place(XYZ point) => toOpening.OfPoint(pair.Source.ToProject?.OfPoint(point) ?? point);
    }

    // The zoom's solids of a source are used only when it extracted the host as well; then their intersection is known too.
    private static SourceMeasurementContext SourceContext(ResolvedPair pair, HostContext host)
    {
        var context = new SourceMeasurementContext(pair.Kind, host.Frame, host.Depth, host.Solids, OwnOpenings: host.OwnOpenings);
        if (pair.Source is { PointGeometry: { } point, Link: { } link, ToProject: { } transform })
        {
            var geometry = point.Linked(new LinkedClashElement(link, pair.Source.Element, transform));
            return context with
            {
                PreExtractedSourceSolids = geometry.Solids,
                PreExtractedSourceHasMeshes = geometry.Meshes.Count != 0,
            };
        }
        return host.Cached && host.PreExtracted is { } preExtracted
            && preExtracted.TryGet(pair.Source.Element, out IReadOnlyList<Solid> solids, out bool hasMeshes)
            ? context with
            {
                PreExtractedSourceSolids = solids,
                PreExtractedSourceHasMeshes = hasMeshes,
                PreComputedIntersection = preExtracted.HasSolidIntersection,
            }
            : context;
    }

    // What is done with the task or opening the search found, or with none: the action, and the box it is asked for or cut.
    private static PlanDecision Decide(PlanScope scope, PlanMeasurements measured, ClashOpeningSettings settings, Level level, SymbolChoice choice)
    {
        ElementId? taskFamily = scope.Mode == ClashOpeningMode.Task ? ClashOpeningSearch.FindTaskFamily(scope.Document) : null;
        double mergeGap = UnitManager.MmToFoot(settings.MergeGapMm);
        var query = new ExistingTargetQuery(
            scope.Clash, scope.Document, scope.Primary.Host, scope.Mode, taskFamily, measured.PairKeys, scope.Frame, measured.Host.Depth,
            measured.Required, mergeGap, measured.HostBox);
        var sizing = new ClashOpeningDecision.Sizing(
            level.ProjectElevation, UnitManager.MmToFoot(settings.SizeStepMm), ElevationStep(scope, settings), scope.IsWall);

        // Our own wall or slab sizes openings and rechecks them by the same geometry-only rule.
        bool cutsOpening = scope.Mode == ClashOpeningMode.Opening;
        List<Taken> seedBodies = [.. measured.Clashes];
        var seedKeys = new HashSet<string>(measured.PairKeys, StringComparer.Ordinal);
        string[] endingInside = cutsOpening && scope.Primary.Source.BlockingPipes is null
            ? CollectOpeningZone(query, measured, settings, seedBodies, seedKeys)
            : [];
        Box3D fitRequired = seedBodies.Count == measured.Clashes.Length
            ? measured.Required
            : ClashOpeningDecision.Union(seedBodies.Select(item => item.Cleared));
        (ClashOpeningDecision.LinkedMatch<LinkedTask> links, Box3D needed) = Fit(seedBodies, query, fitRequired);
        query = query with { Required = needed };
        var requirements = new ClashOpeningDecision.Requirements(query.Required, mergeGap, sizing);

        // The type a task gets, found or new: the choice saved for this host kind, else the model's discipline.
        SymbolChoice symbols = choice.TypeNames.Length > 0
            ? choice with { SelectedName = ResolveSelectedName(choice.TypeNames, scope, settings) }
            : choice;
        IEnumerable<Candidate> candidates = ClashOpeningSearch.FindCandidates(query);
        if (scope.Primary.Source.BlockingPipes is not null)
        {
            // Keep the entire old box and never absorb a second opening for an inferred pair.
            Candidate[] suitable = [.. candidates.Where(found => found.Absorbable && found.Box is { } box
                && ClashOpeningDecision.CanExpandForPipes(box, measured.Bodies, measured.Host.Depth, mergeGap, UnitManager.MmToFoot(1)))];
            if (suitable.Length != 1)
            {
                throw new ClashOpeningException("Неясно, какой проём расширять.");
            }
            candidates = suitable;
        }
        else
        {
            var seed = new ZoneSeed([.. seedBodies], seedKeys);
            candidates = candidates.Select(found => found with { Needed = Recheck(found, measured, query, settings, seed) });
        }
        (Candidate? match, ClashOpeningDecision.Resolution resolution, IReadOnlyList<Candidate> absorbed) =
            ClashOpeningDecision.Plan(requirements, candidates, CheckTaskTypeAndLevel);

        // A task of ours that only neighbours the clash does not come before a link's.
        bool hasOwn = match is not null && (cutsOpening || match.TaggedForClash
            || (match.Box is { } own && measured.Bodies.All(body => ClashOpeningSizing.Covers(own, body))));
        ClashOpeningDecision.LinkedRole role = ClashOpeningDecision.RoleOfLinked(
            links.Covered, seedBodies.Count, links.TooSmall is not null, cutsOpening, hasOwn);
        LinkedPlan? linked = role == ClashOpeningDecision.LinkedRole.None ? null : DescribeLinked(role, links);
        if (linked is { ReplacesOurs: true })
        {
            match = null;
            absorbed = [];
        }
        if (role == ClashOpeningDecision.LinkedRole.Stands)
        {
            resolution = resolution with
            {
                Action = ClashOpeningActionKind.AlreadyCurrent,
                Sized = ClashOpeningDecision.Union(links.Tasks.Select(task => task.Box)),
            };
        }

        HostedOpeningFamily? openingFamily = ResolveOpeningFamily(scope, match);
        return new PlanDecision(match, resolution, symbols, openingFamily, linked, [.. absorbed.Select(other => other.Element)], endingInside);

        bool CheckTaskTypeAndLevel(Candidate? candidate) =>
            scope.Mode == ClashOpeningMode.Task && candidate?.Element is FamilyInstance task
                && (task.LevelId != level.Id || (symbols.SelectedName is { } selected
                    && !string.Equals(task.Symbol.Name, selected, StringComparison.OrdinalIgnoreCase)));
    }

    // Revit measures, ClashOpeningDecision sizes: the plan and the recheck both go through here.
    private static (ClashOpeningDecision.LinkedMatch<LinkedTask> Tasks, Box3D Needed) Fit(IReadOnlyList<Taken> bodies, ExistingTargetQuery query, Box3D searchBox) =>
        ClashOpeningDecision.Fit(bodies, () => [.. ClashOpeningSearch.FindLinkedTasks(query, searchBox).Select(item => (item.Task, item.Box))], query.Depth, query.Mode == ClashOpeningMode.Opening);

    private static Taken Take(ResolvedPair pair, Box3D body, double clearanceMm, HostContext host)
    {
        LinkedTask? task = pair.Kind == ClashOpeningServiceKind.Task
            ? new(ElementIdHelper.GetRaw(pair.Source.Element.Id), pair.Source.Element.Document.Title, pair.Source.Element.Name, pair.Key)
            : null;
        Box3D cleared = ClashOpeningSizing.ExpandWithClearance(body, UnitManager.MmToFoot(clearanceMm),
            host.Depth.Min - host.OverhangFeet, host.Depth.Max + host.OverhangFeet);
        return new(body, cleared, task);
    }

    private static IEnumerable<ResolvedPair> EnumerateNearbyServices(Document document, ClashOpeningElement host, Transform frame, Box3D searched, HashSet<string> skipKeys)
    {
        List<(ClashOpeningElement Source, ClashOpeningServiceKind Kind)> services =
            ClashOpeningSearch.FindServices(document, frame, searched);
        try
        {
            foreach ((ClashOpeningElement source, ClashOpeningServiceKind kind) in services)
            {
                var pair = new ResolvedPair(host, source, kind);
                if (!skipKeys.Contains(pair.Key))
                {
                    yield return pair;
                }
            }
        }
        finally
        {
            services.ForEach(service => service.Source.ToProject?.Dispose());
        }
    }

    // Builds the same opening zone whether the clash started from a link task or from an MEP service:
    // Phase A pulls in nearby link tasks within reach of the seed services; Phase B pulls in co-clashing services within
    // reach of any link task in the zone. Returns what stands in a task but does not go through the host, runs along a
    // slab included: the task's opening is cut all the same, so the preview names it.
    private static string[] CollectOpeningZone(ExistingTargetQuery query, PlanMeasurements measured, ClashOpeningSettings settings, List<Taken> seedBodies, HashSet<string> seedKeys)
    {
        double depthMin = measured.Host.Depth.Min - measured.Host.OverhangFeet;
        double depthMax = measured.Host.Depth.Max + measured.Host.OverhangFeet;
        if (measured.Clashes.Any(clash => clash.Task is null))
        {
            Box3D taskSearch = measured.Required.Expand(query.MergeGapFeet)
                with { MinZ = measured.Host.Depth.Min, MaxZ = measured.Host.Depth.Max };
            int addedTasks = 0;
            foreach (FoundLinkedTask found in ClashOpeningSearch.FindLinkedTasks(query, taskSearch, measured.Host.Solids))
            {
                if (seedKeys.Contains(found.Task.Key))
                {
                    continue;
                }
                bool inReach = false;
                bool overlapsService = false;
                for (int i = 0; i < measured.Clashes.Length; i++)
                {
                    Taken clash = measured.Clashes[i];
                    if (clash.Task is not null)
                    {
                        continue;
                    }
                    inReach |= ClashOpeningDecision.IsInTaskReach(measured.Kinds[i], clash.Body, clash.Cleared, found.Box, query.MergeGapFeet);
                    overlapsService |= ClashOpeningSizing.Overlaps(clash.Body with { MinZ = found.Box.MinZ, MaxZ = found.Box.MaxZ }, found.Box);
                }
                if (!inReach || (!overlapsService && !found.MeetsHost && !ClashOpeningDecision.StandsIn(found.Box, measured.Host.OwnOpenings)))
                {
                    continue;
                }
                Box3D cleared = ClashOpeningSizing.ExpandWithClearance(found.Box, 0, depthMin, depthMax);
                seedBodies.Add(new Taken(found.Box, cleared, found.Task));
                _ = seedKeys.Add(found.Task.Key);
                addedTasks++;
            }
            if (addedTasks > 0)
            {
                _logger.LogInformation("Clash {Clash}: found {Count} link task(s) in opening zone", query.Clash, addedTasks);
            }
        }

        Box3D[] taskBodies = [.. seedBodies.Where(item => item.Task is not null).Select(item => item.Body)];
        if (taskBodies.Length == 0)
        {
            return [];
        }

        double searchMargin = query.MergeGapFeet + UnitManager.MmToFoot(settings.MaxClearanceMm) + UnitManager.MmToFoot(300);
        Box3D searched = ClashOpeningDecision.Union(taskBodies).Expand(searchMargin)
            with { MinZ = measured.Host.Depth.Min, MaxZ = measured.Host.Depth.Max };
        int addedServices = 0;
        List<string> unmeasured = [];
        List<string> endingInside = [];
        foreach (ResolvedPair pair in EnumerateNearbyServices(query.Document, query.Host, query.Frame, searched, seedKeys))
        {
            if (pair.Kind == ClashOpeningServiceKind.Task)
            {
                continue;
            }
            double clearanceMm = settings.GetClearanceMm(pair.Kind);
            double clearanceFeet = UnitManager.MmToFoot(clearanceMm);
            try
            {
                bool inZone = false;
                bool inOwn = false;
                // Never part of the zone, but one crossing a task is still named.
                bool alongSlab = LiesAlongSlab(pair);
                Box3D? body = ClashOpeningGeometry.MeasureBody(pair.Source, SourceContext(pair, measured.Host), out bool meetsHost, Filter);
                if (body is { } ending && (alongSlab || StopsShort(pair, ending, measured.Host))
                    && ClashOpeningDecision.StandsInTask(ending, alongSlab ? CrossedByRun(pair, taskBodies, query.Frame, measured.Host.Depth) : taskBodies,
                        measured.Host.Depth, UnitManager.MmToFoot(1)))
                {
                    string link = pair.Source.Link is null ? "" : $" («{pair.Source.Element.Document.Title}»)";
                    endingInside.Add($"{ElementIdHelper.GetRaw(pair.Source.Element.Id)}{link}");
                }
                if (body is not { } measuredBody || !inZone || (!meetsHost && !inOwn))
                {
                    continue;
                }
                seedBodies.Add(Take(pair, measuredBody, clearanceMm, measured.Host));
                _ = seedKeys.Add(pair.Key);
                addedServices++;

                bool Filter(Box3D candidate)
                {
                    inZone = !alongSlab && !StopsShort(pair, candidate, measured.Host) && InAnyTaskReach(pair.Kind, candidate, clearanceFeet);
                    inOwn = inZone && ClashOpeningDecision.StandsIn(candidate, measured.Host.OwnOpenings);
                    return inZone && !inOwn;
                }
            }
            catch (ClashOpeningException ex)
            {
                unmeasured.Add($"{ElementIdHelper.GetRaw(pair.Source.Element.Id)}: {ex.Message}");
            }
        }

        if (unmeasured.Count > 0)
        {
            _logger.LogWarning("Clash {Clash}: could not measure service(s) inside task: {Failures}",
                query.Clash, string.Join("; ", unmeasured));
        }
        if (addedServices > 0)
        {
            _logger.LogInformation("Clash {Clash}: found {Count} co-clashing service(s) inside task zone",
                query.Clash, addedServices);
        }
        if (endingInside.Count > 0)
        {
            _logger.LogWarning("Clash {Clash}: inside a task but not through the host: {Elements}",
                query.Clash, string.Join(", ", endingInside));
        }
        return [.. endingInside];

        bool InAnyTaskReach(ClashOpeningServiceKind kind, Box3D body, double clearanceFeet)
        {
            Box3D cleared = ClashOpeningSizing.ExpandWithClearance(body, clearanceFeet, depthMin, depthMax);
            return Array.Exists(taskBodies, taskBox => ClashOpeningDecision.IsInTaskReach(kind, body, cleared, taskBox, query.MergeGapFeet));
        }
    }

    // What the clash and everything else running through an existing task or opening need now, by the same rules as a new
    // one. Null when that cannot be judged: then it keeps its size, so no service loses its opening.
    private static Box3D? Recheck(Candidate found, PlanMeasurements measured, ExistingTargetQuery query, ClashOpeningSettings settings, ZoneSeed seed)
    {
        IReadOnlyList<string> keys = ClashOpeningSearch.ReadStoredPairKeys(found.Element);
        if (keys.Count == 0 || found.Box is not { } opened)
        {
            return null;
        }
        if (measured.UnloadedLinks.Length > 0)
        {
            return Kept($"section links are not loaded: {string.Join(", ", measured.UnloadedLinks)}");
        }
        if (!keys.All(key => ClashOpeningSearch.IsPairOf(key, query.Host.Key)))
        {
            return Kept("it also serves another host");
        }
        if (!keys.All(key => ClashOpeningSearch.IsSourceLinkLoaded(query.Document, key)))
        {
            return Kept("the link of a service it was made for is not loaded");
        }

        Box3D searched = opened with { MinZ = query.Depth.Min, MaxZ = query.Depth.Max };
        try
        {
            List<Taken> standing = [.. seed.Bodies];
            bool neverShrink = false;
            foreach (ResolvedPair pair in EnumerateNearbyServices(query.Document, query.Host, query.Frame, searched, seed.Keys))
            {
                bool tagged = keys.Contains(pair.Key);
                if (LiesAlongSlab(pair))
                {
                    // It gets no room of its own, but the opening may date from a narrower along-slab angle: never cut it off.
                    // Read by its axis: the box of a slanted run covers openings far from it.
                    if (!neverShrink)
                    {
                        neverShrink = tagged || CrossedByRun(pair, [opened], query.Frame, query.Depth).Length > 0;
                    }
                    continue;
                }
                if (MeasureStanding(pair, measured.Host, searched, tagged) is not { } body)
                {
                    continue;
                }
                double clearanceMm = settings.GetClearanceMm(pair.Kind);
                standing.Add(Take(pair, body, clearanceMm, measured.Host));
            }
            // The initial fit already included every service when this opening has no other occupants.
            Box3D needed = query.Required;
            if (standing.Count > seed.Bodies.Length)
            {
                Box3D around = ClashOpeningDecision.Union(standing.Select(item => item.Cleared));
                needed = Fit(standing, query, around).Needed;
            }
            if (neverShrink)
            {
                if (ClashOpeningSizing.Covers(opened, needed))
                {
                    return Kept("a run along the slab crosses it");
                }
                needed = needed.Union(opened);
            }
            _logger.LogInformation("Clash {Clash}: existing {Id} rechecked: other services={Services}, along slab={AlongSlab}, opened={Opened}, needed={Needed} (mm)",
                query.Clash, ElementIdHelper.GetRaw(found.Element.Id), standing.Count - seed.Bodies.Length, neverShrink,
                ClashGeometryBounds.DescribeMm(opened), ClashGeometryBounds.DescribeMm(needed));
            return needed;
        }
        catch (ClashOpeningException ex)
        {
            return Kept(ex.Message);
        }

        Box3D? Kept(string reason)
        {
            _logger.LogInformation("Clash {Clash}: existing {Id} keeps its size: {Reason}",
                query.Clash, ElementIdHelper.GetRaw(found.Element.Id), reason);
            return null;
        }
    }

    // The clipped section is sufficient for an existing opening, even if the Boolean at its edge failed.
    private static Box3D? MeasureSection(ResolvedPair pair, HostContext host) =>
        ClashOpeningGeometry.MeasureBody(pair.Source, SourceContext(pair, host) with { PreComputedIntersection = true }, out _);

    // The body of a service that runs through an opening; null for one that only passes near it. One that is only partly in
    // it may still need it, so nothing can be judged then.
    private static Box3D? MeasureStanding(ResolvedPair pair, HostContext host, Box3D opened, bool tagged)
    {
        Box3D? body = pair.Kind == ClashOpeningServiceKind.Task && !tagged
            ? ClashOpeningSearch.TryMeasureLinkedTask(pair.Source, host.Frame, primaryOptionOnly: true)
            : MeasureSection(pair, host);
        if (body is not { } measured || !ClashOpeningSizing.Overlaps(measured, opened)
            || (pair.Kind == ClashOpeningServiceKind.Task && !tagged && !ClashOpeningDecision.IsHostsTask(measured, host.Depth)))
        {
            return null;
        }
        if (StopsShort(pair, measured, host))
        {
            // A run ending inside gets no new opening, but what it has is not taken from under it.
            return pair.IsRun
                ? throw new ClashOpeningException($"run {ElementIdHelper.GetRaw(pair.Source.Element.Id)} ends inside the host")
                : null;
        }
        return ClashOpeningDecision.StandsIn(measured, opened)
            ? measured
            : throw new ClashOpeningException($"service {ElementIdHelper.GetRaw(pair.Source.Element.Id)} is only partly in it");
    }

    // A floor opening is cut through the slab: nothing to snap its elevation to.
    private static double ElevationStep(PlanScope scope, ClashOpeningSettings settings) =>
        scope.Mode == ClashOpeningMode.Opening && !scope.IsWall ? 0 : UnitManager.MmToFoot(settings.ElevationStepMm);

    // Without the family (e.g. the 2023 wall family in older Revit) the mode falls back to a plain Revit opening; an older
    // native opening keeps being updated as a native opening.
    private static HostedOpeningFamily? ResolveOpeningFamily(PlanScope scope, Candidate? match) =>
        scope.Mode != ClashOpeningMode.Opening || match?.Element is Opening
            ? null
            : ClashOpeningHostedFamily.Resolve(scope.Document, scope.IsWall);

    private static ClashOpeningPreview ToPreview(ClashIssue issue, OpeningPlan plan, long? appliedElementId = null)
    {
        double widthMm = UnitManager.FootToMm(plan.SizedBox.MaxX - plan.SizedBox.MinX, 1);
        double heightMm = UnitManager.FootToMm(plan.SizedBox.MaxY - plan.SizedBox.MinY, 1);
        double thicknessMm = UnitManager.FootToMm(plan.SizedBox.MaxZ - plan.SizedBox.MinZ, 1);
        double clearanceMm = UnitManager.FootToMm(plan.ClearanceFeet, 1);

        // The elevation is read where a task's insertion point goes.
        XYZ origin = TaskPlacement(plan);
        XYZ worldPoint = plan.Frame.OfPoint(origin);
        // The overhang runs along Z only in a slab; in a wall it is horizontal and leaves the elevation alone.
        double overhangAlongZ = plan.IsWall ? 0 : plan.OverhangFeet;
        double offsetFeet = worldPoint.Z - plan.Level.ProjectElevation - overhangAlongZ;
        double elevationMm = UnitManager.FootToMm(offsetFeet, 1);

        ClashOpeningActionKind displayAction = appliedElementId.HasValue ? ClashOpeningActionKind.AlreadyCurrent : plan.Action;
        // A link's task only sizing our cut is not what gets updated or merged.
        long? existingId = appliedElementId
            ?? (plan.LinkedInstead is { } linked ? linked.Id
                : plan.ExistingElement is { } existing ? ElementIdHelper.GetRaw(existing.Id) : null);
        string[] symbolNames = plan.Symbols.TypeNames;

        // Said before the press: these are deleted by it.
        string? absorbedNote = plan.Absorbed.Length > 0 && !appliedElementId.HasValue
            ? $"Удалятся при объединении: ID {DescribeIds(plan.Absorbed)}."
            : null;
        string?[] notes = [plan.Linked?.Note, plan.Warning, absorbedNote];
        string warnings = string.Join(" ", notes.Where(text => text is not null));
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
            warnings);

        OverlaySegment[] segments = displayAction == ClashOpeningActionKind.AlreadyCurrent
            ? []
            : ClashGeometryExtractor.BuildBoxSegments(plan.SizedBox, OverlaySegmentKind.OpeningPreview, plan.Frame);

        // A task or opening that was there before the press leaves only the report entry, so the button waits until the
        // clash can be marked resolved. The same state right after a placement leaves nothing to do, so the button stays off.
        bool resolveOnly = !appliedElementId.HasValue && displayAction == ClashOpeningActionKind.AlreadyCurrent;
        ClashPreviewKind kind = resolveOnly ? ClashPreviewKind.ResolveOnly : ClashPreviewKind.Placement;

        ClashMessageSeverity severity = plan.Linked is { Blocks: true } || !string.IsNullOrWhiteSpace(plan.Warning)
            ? ClashMessageSeverity.Warning
            : displayAction == ClashOpeningActionKind.AlreadyCurrent
                ? ClashMessageSeverity.Success
                : ClashMessageSeverity.Info;

        var button = ClashOpeningPresentation.PlacementButton(displayAction, plan.Mode, plan.ExpandsForPipes,
            plan.Linked is { Blocks: true });
        return new ClashOpeningPreview(
            issue,
            plan.IsWall,
            ClashOpeningPresentation.FormatSummary(summaryInfo),
            button.Label,
            button.CanExecute,
            symbolNames,
            segments,
            Severity: severity,
            Kind: kind);
    }

    private static LinkedPlan DescribeLinked(ClashOpeningDecision.LinkedRole role, ClashOpeningDecision.LinkedMatch<LinkedTask> links)
    {
        bool small = role == ClashOpeningDecision.LinkedRole.Blocks && links.TooSmall is not null;
        (LinkedTask task, Box3D box) = small ? links.TooSmall!.Value : links.Tasks[0];
        string size = FormatDimensionsMm(box.MaxX - box.MinX, box.MaxY - box.MinY, box.MaxZ - box.MinZ);
        string verdict = small ? "мало, увеличьте в связи"
            : role == ClashOpeningDecision.LinkedRole.Blocks ? "не у всех выбранных: по одной"
            : "подходит";
        return new LinkedPlan(role, task.Id, $"Задание в связи «{task.LinkName}», «{task.FamilyName}» (ID {task.Id}), {size}: {verdict}.");
    }

    private static (ElementId Id, string Message) ExecuteTask(Document document, OpeningPlan plan)
    {
        using Schema schema = ClashOpeningSearch.GetOrCreateSchema();
        string pairData = ReadPairData(plan, schema);
        string removed = DescribeIds(plan.Absorbed);
        string transactionName = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Обновить задание на отверстие",
            ClashOpeningActionKind.Merge => "Объединить задания на отверстие",
            _ => "Создать задание на отверстие",
        };

        ElementId id = ClashOpeningTransaction.RunTransaction(document, transactionName, "Проверьте семейство и доступ к редактированию.", () =>
        {
            // The family is loaded in this transaction, so a rejected task rolls the load back too.
            // Its type was chosen by name, before the family was in the model.
            FamilySymbol symbol = LoadBundledTaskSymbol(document, plan.Symbols.SelectedName);
            var context = new TaskUpdateContext(symbol, plan.Level, TaskPlacement(plan), plan.SizedBox);
            using var subTransaction = new SubTransaction(document);
            if (subTransaction.Start() != TransactionStatus.Started)
            {
                throw new ClashOpeningException("Задание не вставлено.");
            }

            if (plan.Absorbed.Length > 0)
            {
                _ = document.Delete([.. plan.Absorbed.Select(other => other.Id)]);
            }

            FamilyInstance task = plan.ExistingElement is FamilyInstance existing
                ? UpdateTaskInstance(document, existing, plan, context)
                : InsertTaskInstance(document, plan, context);

            Box3D actual = RequirePlacedTask(task, plan);
            if (plan.ExistingElement is null
                && ClashOpeningSearch.FindSpatialDuplicateTask(document, task, plan.Frame, actual, plan.IsWall) is { } duplicate)
            {
                throw new ClashOpeningException($"Уже есть такое задание (ID {ElementIdHelper.GetRaw(duplicate.Id)}).");
            }

            using var entity = new Entity(schema);
            entity.Set(ClashOpeningSearch.PairField, pairData);
            task.SetEntity(entity);

            if (subTransaction.Commit() != TransactionStatus.Committed)
            {
                throw new ClashOpeningException("Изменение задания отменено.");
            }
            return task.Id;
        }) ?? throw new ClashOpeningException("Изменение задания отменено.");

        Element? placedTask = id.ToElementOrDefault(document);
        string workset = placedTask is null ? "-" : ClashOpeningHostedFamily.DescribeWorkset(document, placedTask);
        _logger.LogInformation(
            "Clash {Clash}: opening task {Action} succeeded: id={Id}, family={Family}, pairs={PairCount}, workset={Workset}",
            plan.Clash, plan.Action, ElementIdHelper.GetRaw(id), TaskFamilyName, plan.PairKeys.Length, workset);
        return (id, Outcome(plan, id, removed));
    }

    // The pairs the task or opening already served come first: one merged into keeps the clashes it was tagged with.
    private static string ReadPairData(OpeningPlan plan, Schema schema)
    {
        Element?[] served = [plan.ExistingElement, .. plan.Absorbed];
        IEnumerable<string> storedKeys = served.OfType<Element>().SelectMany(element => ClashOpeningSearch.ReadStoredPairKeys(element, schema));
        return ClashOpeningSizing.FormatStoredPairs(storedKeys.Concat(plan.PairKeys));
    }

    private static string DescribeIds(Element[] elements) =>
        string.Join(", ", elements.Select(element => ElementIdHelper.GetRaw(element.Id)));

    // Where the insertion point of the task goes and the preview reads its elevation:
    // the bottom centre of the wall's mid-depth, the top face centre in a slab.
    private static XYZ TaskPlacement(OpeningPlan plan)
    {
        Box3D box = plan.SizedBox;
        var origin = new XYZ(
            (box.MinX + box.MaxX) / 2,
            plan.IsWall ? box.MinY : (box.MinY + box.MaxY) / 2,
            plan.IsWall ? (box.MinZ + box.MaxZ) / 2 : box.MaxZ);
        return plan.Frame.OfPoint(origin);
    }

    private static (ElementId Id, string Message) ExecuteOpening(Document document, OpeningPlan plan)
    {
        using Schema schema = ClashOpeningSearch.GetOrCreateSchema();
        string pairData = ReadPairData(plan, schema);
        string removed = DescribeIds(plan.Absorbed);
        string transactionName = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Обновить отверстие",
            ClashOpeningActionKind.Merge => "Объединить отверстия",
            _ => "Вырезать отверстие",
        };

        Element host = plan.Host.Element;
        ElementId assemblyId = host.AssemblyInstanceId;
        string assembly = assemblyId == ElementId.InvalidElementId ? "none" : ElementIdHelper.GetRaw(assemblyId).ToString(CultureInfo.InvariantCulture);
        _logger.LogInformation("Opening host={Host}, assembly={Assembly}, workset={Workset}",
            ElementIdHelper.GetRaw(host.Id), assembly, ClashOpeningHostedFamily.DescribeWorkset(document, host));

        // Read before any attempt: a deleted element is not touched again, a rolled back one comes back under its ID.
        ElementId[] absorbed = [.. plan.Absorbed.Select(other => other.Id)];
        HostedOpeningFamily? family = plan.OpeningFamily;
        ElementId? id = Attempt(family);
        if (id is null)
        {
            _logger.LogWarning("Clash {Clash}: family placement rolled back. Trying native opening, assembly={Assembly}",
                plan.Clash, assembly);
            family = null;
            id = Attempt(null) ?? throw new ClashOpeningException("Не вырезано отверстие.");
        }

        _logger.LogInformation("Clash {Clash}: opening cut {Action} succeeded: id={Id}, family={Family}, pairs={PairCount}",
            plan.Clash, plan.Action, ElementIdHelper.GetRaw(id), family?.FamilyName ?? "Opening", plan.PairKeys.Length);
        string message = Outcome(plan, id, removed);
        return (id, family is null ? $"{message} Без семейства." : message);

        ElementId? Attempt(HostedOpeningFamily? selected) => ClashOpeningTransaction.RunTransaction(document, transactionName, "Проверьте геометрию конструкции.", () =>
        {
            // Measure the intact host when replacing a native opening, even if the new hole is smaller.
            ElementId[] removed = plan.ExistingElement is Opening old ? [.. absorbed, old.Id] : absorbed;
            if (removed.Length > 0)
            {
                _ = document.Delete(removed);
                document.Regenerate();
            }
            double hostVolumeBefore = ClashOpeningCut.MeasureElementSolidVolume(host);
            Element created;
            if (selected is not null)
            {
                try
                {
                    created = ClashOpeningHostedFamily.Apply(
                        document, plan.ExistingElement as FamilyInstance, host, plan.Level, selected, plan.Frame, plan.SizedBox, plan.Depth);
                }
                catch (ClashOpeningException ex) when (plan.ExistingElement is null)
                {
                    _logger.LogWarning(ex, "Cannot place family {Family}: {Details}", selected.FamilyName, ex.Details);
                    return null;
                }
            }
            else
            {
                if (plan.ExistingElement is FamilyInstance)
                {
                    throw new ClashOpeningException("Замена семейства удалит зависимости: отменено.");
                }
                created = CreateOpeningElement(document, plan);
            }
            if (!ClashOpeningCut.Verify(host, assemblyId, created, hostVolumeBefore, plan.ExistingElement is FamilyInstance))
            {
                return null;
            }

            using Transform toOpening = plan.Frame.Inverse;
            Box3D? actualBox = ClashOpeningSearch.ReadExistingOpeningBox(created, plan.Frame, toOpening, plan.Depth, plan.IsWall);
            if (actualBox is not { } actual || !ClashOpeningSizing.Covers(actual, plan.RequiredBox))
            {
                throw new ClashOpeningException("Отверстие мало. Проверьте края конструкции.")
                {
                    Details = $"opening {ElementIdHelper.GetRaw(created.Id)}: cut {ClashGeometryBounds.DescribeMm(actualBox)} mm, required {ClashGeometryBounds.DescribeMm(plan.RequiredBox)} mm"
                };
            }

            using var entity = new Entity(schema);
            entity.Set(ClashOpeningSearch.PairField, pairData);
            created.SetEntity(entity);
            return created.Id;
        }, retryFamilyCut: selected is not null && plan.ExistingElement is null);
    }

    // The status line of a task or an opening that was placed, updated or merged: what happened, its ID, size and what was deleted.
    private static string Outcome(OpeningPlan plan, ElementId id, string removed)
    {
        double width = plan.SizedBox.MaxX - plan.SizedBox.MinX;
        double height = plan.SizedBox.MaxY - plan.SizedBox.MinY;
        double thickness = plan.SizedBox.MaxZ - plan.SizedBox.MinZ;
        string verb = (plan.Action, plan.Mode) switch
        {
            (ClashOpeningActionKind.Update, ClashOpeningMode.Task) => "Задание обновлено",
            (ClashOpeningActionKind.Merge, ClashOpeningMode.Task) => "Задания объединены",
            (_, ClashOpeningMode.Task) => "Задание создано",
            (ClashOpeningActionKind.Update, _) => "Отверстие обновлено",
            (ClashOpeningActionKind.Merge, _) => "Отверстия объединены",
            _ => "Отверстие вырезано",
        };
        string deleted = removed.Length > 0 ? $" Удалены: ID {removed}." : "";
        return $"Готово! {verb} (ID {ElementIdHelper.GetRaw(id)}), {FormatDimensionsMm(width, height, thickness)}.{deleted}";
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
                ?? throw new ClashOpeningException("Не вырезано отверстие в стене.");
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
            ?? throw new ClashOpeningException("Не вырезано отверстие в плите.");
    }

    private static FamilyInstance InsertTaskInstance(Document document, OpeningPlan plan, TaskUpdateContext context)
    {
        if (!context.Symbol.IsActive)
        {
            context.Symbol.Activate();
        }

        FamilyInstance task = document.Create.NewFamilyInstance(context.Point, context.Symbol, context.Level, StructuralType.NonStructural)
            ?? throw new ClashOpeningException("Семейство не размещено.");
        return ApplyBundledTask(document, task, plan, context);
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
        return ApplyBundledTask(document, task, plan, context);
    }

    // Wall and slab tasks share one family; its depth across the host is «Толщина», so one type fits both.
    private static FamilyInstance ApplyBundledTask(Document document, FamilyInstance task, OpeningPlan plan, TaskUpdateContext context)
    {
        Box3D box = context.Box;
        bool isWall = plan.IsWall;
        ClashOpeningHostedFamily.SetLength(task, _bundledWidth, box.MaxX - box.MinX);
        ClashOpeningHostedFamily.SetLength(task, _bundledHeight, isWall ? box.MaxY - box.MinY : box.MaxZ - box.MinZ);
        ClashOpeningHostedFamily.SetLength(task, _bundledThickness, isWall ? box.MaxZ - box.MinZ : box.MaxY - box.MinY);
        document.Regenerate();
        double turned = AlignFacing(document, task, plan.Frame, context.Point);
        document.Regenerate();

        // The insertion point inside the family is unknown, so the measured body is moved onto the target box centre.
        using Transform toOpening = plan.Frame.Inverse;
        Box3D body = ClashOpeningGeometry.MeasureTask(task, toOpening)
            ?? throw new ClashOpeningException($"Нет геометрии у «{TaskFamilyName}».");
        XYZ shift = plan.Frame.OfVector(new XYZ(
            (box.MinX + box.MaxX - body.MinX - body.MaxX) / 2,
            (box.MinY + box.MaxY - body.MinY - body.MaxY) / 2,
            (box.MinZ + box.MaxZ - body.MinZ - body.MaxZ) / 2));
        // Written before the task is checked: the body is where the family put it, the shift moves it onto the sized box.
        _logger.LogInformation("Clash {Clash}: opening task placed: id={Id}, type={Type}, turned={Turned}, body={Body} mm, shift={Shift} mm",
            plan.Clash, ElementIdHelper.GetRaw(task.Id), context.Symbol.Name, ClashGeometryBounds.DescribeDeg(turned),
            ClashGeometryBounds.DescribeMm(body), ClashGeometryBounds.DescribeMm(shift));
        if (shift.GetLength() > Tolerance)
        {
            ElementTransformUtils.MoveElement(document, task.Id, shift);
            document.Regenerate();
        }
        return task;
    }

    // Returns the angle the task was turned by, 0 if none.
    // The family's width runs along its facing, so the facing goes to the opening X axis (see ReadTaskBox).
    private static double AlignFacing(Document document, FamilyInstance task, Transform frame, XYZ pivot)
    {
        double angle = task.FacingOrientation.AngleOnPlaneTo(frame.BasisX, XYZ.BasisZ);
        if (Math.Abs(angle) <= Tolerance)
        {
            return 0;
        }

        using Line axis = Line.CreateUnbound(pivot, XYZ.BasisZ);
        ElementTransformUtils.RotateElement(document, task.Id, axis, angle);
        return angle;
    }

    // The task is read back from the model: what Revit placed must be the plan, or the transaction is rolled back.
    // Returns the box the task opens, in the opening axes.
    private static Box3D RequirePlacedTask(FamilyInstance task, OpeningPlan plan)
    {
        using Transform toOpening = plan.Frame.Inverse;
        // Judged by the measured body, so a wrong axis guess cannot pass as oversized.
        Box3D? taskBox = ClashOpeningSearch.ReadTaskBox(task, plan.Frame, toOpening, plan.IsWall);
        bool levelOk = task.LevelId == plan.Level.Id;
        bool boxOk = taskBox is { } actual
            && ClashOpeningSizing.Covers(actual, plan.RequiredBox) && ClashOpeningSizing.MatchesBox(actual, plan.SizedBox);
        if (!levelOk || !boxOk)
        {
            throw new ClashOpeningException("Неверный размер задания. Проверьте семейство.")
            {
                Details = $"task {ElementIdHelper.GetRaw(task.Id)} after placement: level={ElementIdHelper.GetRaw(task.LevelId)} " +
                    $"(expected {ElementIdHelper.GetRaw(plan.Level.Id)}), box={ClashGeometryBounds.DescribeMm(taskBox)} mm, " +
                    $"sized={ClashGeometryBounds.DescribeMm(plan.SizedBox)} mm, levelOk={levelOk}, placedExactly={boxOk}"
            };
        }
        return taskBox!.Value;
    }

    /// <summary>
    /// The types the bundled task family offers. Null when the plugin ships no such family, so no task can be placed.
    /// </summary>
    private static SymbolChoice? LoadSymbols(Document document)
    {
        return ClashOpeningFamilies.IsBundled(TaskFamilyName)
            ? new SymbolChoice(ClashOpeningFamilies.ReadTypeNames(document, TaskFamilyName), null)
            : null;
    }

    private static FamilySymbol[] SymbolsOf(Family family) =>
        [.. FamilyHelper.GetSymbols(family)
            .OrderBy(symbol => symbol.Name, StringComparer.CurrentCultureIgnoreCase)];

    private static FamilySymbol LoadBundledTaskSymbol(Document document, string? preferredName)
    {
        if (!ClashOpeningFamilies.IsBundled(TaskFamilyName))
        {
            throw new ClashOpeningException(TaskFamilyMissing);
        }
        Family family = ClashOpeningFamilies.EnsureLoaded(document, TaskFamilyName)
            ?? throw new ClashOpeningException(TaskFamilyMissing);
        FamilySymbol[] symbols = SymbolsOf(family);
        FamilySymbol? symbol = preferredName is null
            ? symbols.FirstOrDefault()
            : symbols.FirstOrDefault(candidate => string.Equals(candidate.Name, preferredName, StringComparison.OrdinalIgnoreCase));
        if (symbol is null)
        {
            throw new ClashOpeningException(preferredName is null
                ? "В семействе задания нет типов."
                : $"В семействе задания не найден тип «{preferredName}».");
        }
        return symbol;
    }

    private static string? ResolveSelectedName(string[] typeNames, PlanScope scope, ClashOpeningSettings settings)
    {
        string? systemName = scope.Primary.Source.Element.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString();
        var context = new ClashOpeningSymbolContext(
            settings.GetPreferredSymbolName(scope.IsWall),
            scope.Primary.Kind,
            scope.Primary.Source.Element.Document.Title,
            systemName);
        return ClashOpeningSymbolSelector.Select(typeNames, context);
    }

    private static Level ResolveLevel(Document document, ClashOpeningElement host)
    {
        if (host.Element.LevelId.ToElementOrDefault(host.Element.Document) is not Level sourceLevel)
        {
            throw new ClashOpeningException("Не определён уровень конструкции.");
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
            .FirstOrDefault() ?? throw new ClashOpeningException("В модели нет уровня для задания.");
    }

    private static string FormatDimensionsMm(double widthFeet, double heightFeet, double thicknessFeet)
    {
        double widthMm = UnitManager.FootToMm(widthFeet, 1);
        double heightMm = UnitManager.FootToMm(heightFeet, 1);
        double thicknessMm = UnitManager.FootToMm(thicknessFeet, 1);
        return string.Format(CultureInfo.InvariantCulture, "{0:0.#} × {1:0.#} × {2:0.#} мм", widthMm, heightMm, thicknessMm);
    }
}
