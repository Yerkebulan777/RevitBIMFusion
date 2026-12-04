using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using System.Globalization;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningPreview(
    ClashIssue Issue,
    bool IsWall,
    string SummaryText,
    string ButtonLabel,
    bool CanExecute,
    string[] AvailableSymbols,
    OverlaySegment[] PreviewSegments,
    bool IsError = false);

internal sealed record ClashOpeningExecutionResult(
    bool Succeeded,
    string Message,
    ClashOpeningPreview? UpdatedPreview);

internal sealed record OpeningPreviewRequest(
    Document Document,
    ClashIssue Issue,
    ClashOpeningElement First,
    ClashOpeningElement Second,
    ClashOpeningSettings Settings,
    PreExtractedClashSolids? PreExtracted = null);

internal static class ClashOpeningTask
{
    private sealed record Placement(XYZ Point, double Width, double Height, double Thickness);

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
        FamilySymbol[] AvailableSymbols,
        FamilySymbol? SelectedSymbol,
        Element? ExistingElement,
        string? HostBoundsWarning,
        HostedOpeningFamily? OpeningFamily,
        bool BundledTask) : IDisposable
    {
        public void Dispose() => Frame.Dispose();
    }

    private sealed record TaskUpdateContext(
        FamilySymbol Symbol,
        Level Level,
        double SlabOverhang,
        string PairData,
        Placement Placement,
        Box3D Box);

    private sealed record ExistingTargetQuery(
        Document Document,
        ClashOpeningElement Host,
        ClashOpeningMode Mode,
        FamilySymbol[] Symbols,
        IReadOnlyList<string> PairKeys,
        Transform Frame,
        (double Min, double Max) Depth,
        Box3D Required,
        double MergeGapFeet,
        bool IsWall);

    private sealed record ExistingTargetMatch(
        ClashOpeningActionKind Action,
        Element? ExistingElement,
        Box3D? ExistingBox,
        bool HasOtherPairs);

    private sealed class MergeCandidateTracker(Box3D _required, double _mergeGapFeet)
    {
        private Element? _bestCandidate;
        private Box3D? _bestBox;
        private bool _bestCovers;
        private double _bestDistanceSq = double.PositiveInfinity;

        public ExistingTargetMatch Result => _bestCandidate is not null
            ? new ExistingTargetMatch(ClashOpeningActionKind.Merge, _bestCandidate, _bestBox, HasOtherPairs: true)
            : new ExistingTargetMatch(ClashOpeningActionKind.Create, null, null, HasOtherPairs: false);

        public void Consider(Element candidate, Box3D existingBox)
        {
            bool covers = ClashOpeningSizing.Covers(existingBox, _required);
            if (!covers && !ClashOpeningSizing.CanMergeInOpeningPlane(existingBox, _required, _mergeGapFeet))
            {
                return;
            }

            double distanceSq = ClashOpeningSizing.SquaredDistanceInOpeningPlane(existingBox, _required);
            if (_bestCandidate is null
                || (covers && !_bestCovers)
                || (covers == _bestCovers && distanceSq < _bestDistanceSq))
            {
                _bestCandidate = candidate;
                _bestBox = existingBox;
                _bestCovers = covers;
                _bestDistanceSq = distanceSq;
            }
        }
    }

    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private const double SpatialSearchPaddingFeet = 1.0;
    // Thin partitions and finishes are cut on site without a task.
    private const int MinHostThicknessMm = 100;
    private const string PairField = "SourceHostPair";
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningTask));
    private static readonly Guid _schemaId = new("625f915e-d269-4498-8cb5-df72ad6a1453");
    private static readonly Guid _widthId = new("8f2e4f93-9472-4941-a65d-0ac468fd6a5d");
    private static readonly Guid _heightId = new("da753fe3-ecfa-465b-9a2c-02f55d0c2ff1");
    private static readonly Guid _thicknessId = new("293f055d-6939-4611-87b7-9a50d0c1f50e");
    private static readonly Guid _baseLevelId = new("9f5f7e49-616e-436f-9acc-5305f34b6933");
    private static readonly Guid _offsetId = new("515dc061-93ce-40e4-859a-e29224d80a10");
    private static readonly Guid _loadBearingId = new("755e4dbe-bf9c-4a6c-abf4-0aed4cb80a17");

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
            using OpeningPlan plan = BuildPlan(request.Document, [(request.First, request.Second)], request.Settings, request.PreExtracted);
            return ToPreview(request.Issue, plan);
        }
        catch (ClashOpeningException ex)
        {
            ClashOpeningElement host = request.First.Element is Wall or Floor ? request.First : request.Second;
            bool isWall = host.Element is Wall;
            ClashOpeningMode mode = request.Settings.ResolveMode(host.Link is null);
            FamilySymbol[] symbols = mode == ClashOpeningMode.Task ? LoadSymbols(request.Document, isWall).Symbols : [];
            string[] symbolNames = symbols.Select(symbol => symbol.Name).ToArray();
            return new ClashOpeningPreview(
                request.Issue,
                isWall,
                ex.Message,
                ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, mode),
                CanExecute: false,
                symbolNames,
                [],
                IsError: true);
        }
    }

    public static ClashOpeningExecutionResult Execute(UIDocument uiDocument, IReadOnlyList<(ClashOpeningElement First, ClashOpeningElement Second)> pairs, ClashOpeningSettings settings, ClashIssue? singleIssue = null)
    {
        if (pairs.Count == 0)
        {
            return new ClashOpeningExecutionResult(false, "Выберите коллизии для создания задания или отверстия.", null);
        }

        Document document = uiDocument.Document;
        using OpeningPlan plan = BuildPlan(document, pairs, settings, preExtracted: null);

        if (plan.Action == ClashOpeningActionKind.AlreadyCurrent && plan.ExistingElement is { } current)
        {
            uiDocument.Selection.SetElementIds([current.Id]);
            uiDocument.RefreshActiveView();
            long rawId = ElementIdHelper.GetRaw(current.Id);
            string noun = plan.Mode == ClashOpeningMode.Opening ? "Отверстие" : "Задание";
            ClashOpeningPreview? preview = singleIssue is null ? null : ToPreview(singleIssue, plan);
            return new ClashOpeningExecutionResult(false, $"{noun} уже актуально (ID {rawId}).", preview);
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

    private static OpeningPlan BuildPlan(Document document, IReadOnlyList<(ClashOpeningElement First, ClashOpeningElement Second)> pairs, ClashOpeningSettings settings, PreExtractedClashSolids? preExtracted)
    {
        ClashOpeningSettings cleanSettings = settings.Sanitize();
        var resolvedPairs = new List<(ClashOpeningElement Host, ClashOpeningElement Source, ClashOpeningServiceKind ServiceKind)>(pairs.Count);
        var seenPairs = new HashSet<string>(StringComparer.Ordinal);

        foreach ((ClashOpeningElement first, ClashOpeningElement second) in pairs)
        {
            ClashOpeningElement host = first.Element is Wall or Floor ? first : second;
            ClashOpeningElement source = ReferenceEquals(host, first) ? second : first;
            if (host.Element is not (Wall or Floor) || !ClashOpeningGeometry.TryGetServiceKind(source.Element, out ClashOpeningServiceKind kind))
            {
                throw new ClashOpeningException("Выберите коллизии стены или перекрытия с трубой, воздуховодом или лотком.");
            }
            if (resolvedPairs.Count > 0 && !string.Equals(resolvedPairs[0].Host.Key, host.Key, StringComparison.Ordinal))
            {
                throw new ClashOpeningException("Для общего отверстия выберите коллизии одной стены или перекрытия.");
            }
            string pairKey = $"{source.Key}\n{host.Key}";
            if (seenPairs.Add(pairKey))
            {
                resolvedPairs.Add((host, source, kind));
            }
        }

        ClashOpeningElement primaryHost = resolvedPairs[0].Host;
        ClashOpeningElement primarySource = resolvedPairs[0].Source;
        ClashOpeningServiceKind primaryKind = resolvedPairs[0].ServiceKind;
        bool isWall = primaryHost.Element is Wall;
        bool hostIsLocal = primaryHost.Link is null;
        ClashOpeningMode mode = cleanSettings.ResolveMode(hostIsLocal);

        if (mode == ClashOpeningMode.Opening && primaryHost.Element is Wall wall && wall.WallType.Kind != WallKind.Basic)
        {
            throw new ClashOpeningException("Вырезание проёма поддерживается только для базовых стен. Переключите режим в ⚙ на «Задание».");
        }

        (FamilySymbol[] symbols, bool bundledTask) = mode == ClashOpeningMode.Task ? LoadSymbols(document, isWall) : (Array.Empty<FamilySymbol>(), false);
        FamilySymbol? selectedSymbol = symbols.Length > 0
            ? ResolveSelectedSymbol(symbols, isWall, primaryKind, primarySource, cleanSettings)
            : null;

        Transform frame = ClashOpeningGeometry.CreateFrame(primaryHost, primarySource);
        ExtractedElementGeometry? extractedHost = null;
        try
        {
            (double Min, double Max) depth = ClashOpeningGeometry.MeasureHostDepth(primaryHost, frame);
            if (depth.Max - depth.Min < UnitManager.MmToFoot(MinHostThicknessMm) - Tolerance)
            {
                throw new ClashOpeningException($"Конструкция тоньше {MinHostThicknessMm} мм: отверстие и задание не нужны.");
            }
            double slabOverhang = mode == ClashOpeningMode.Task && !isWall ? UnitManager.MmToFoot(50) : 0;
            double minDepth = depth.Min - slabOverhang;
            double maxDepth = depth.Max + slabOverhang;

            IReadOnlyList<Solid> hostSolids;
            bool hostCached = false;
            if (preExtracted is not null && preExtracted.TryGet(primaryHost.Element, out IReadOnlyList<Solid> cachedHost, out bool cachedHostHasMeshes))
            {
                ClashOpeningGeometry.RequireValidSolids(cachedHost, cachedHostHasMeshes);
                hostSolids = cachedHost;
                hostCached = true;
            }
            else
            {
                extractedHost = ClashOpeningGeometry.ExtractHostSolids(primaryHost);
                hostSolids = extractedHost.Solids;
            }

            using Transform toOpening = frame.Inverse;
            Box3D? hostBoxInFrame = ClashGeometryBounds.MeasureSolids(hostSolids, toOpening);

            Box3D? combinedRequired = null;
            double maxClearanceMm = 0;
            var pairKeys = new List<string>(resolvedPairs.Count);

            foreach ((ClashOpeningElement host, ClashOpeningElement source, ClashOpeningServiceKind kind) in resolvedPairs)
            {
                IReadOnlyList<Solid>? cachedSourceSolids = null;
                bool cachedSourceHasMeshes = false;
                bool? preComputedIntersection = null;
                if (hostCached && preExtracted!.TryGet(source.Element, out IReadOnlyList<Solid> foundSource, out bool foundHasMeshes))
                {
                    cachedSourceSolids = foundSource;
                    cachedSourceHasMeshes = foundHasMeshes;
                    preComputedIntersection = preExtracted.HasSolidIntersection;
                }

                var measurementContext = new SourceMeasurementContext(kind, frame, depth, hostSolids, cachedSourceSolids, cachedSourceHasMeshes, preComputedIntersection);
                Box3D body = ClashOpeningGeometry.MeasureSource(source, measurementContext);

                double clearanceMm = cleanSettings.GetClearanceMm(kind);
                if (clearanceMm > maxClearanceMm)
                {
                    maxClearanceMm = clearanceMm;
                }
                double clearanceFeet = UnitManager.MmToFoot(clearanceMm);
                Box3D singleRequired = ClashOpeningSizing.ExpandWithClearance(body, clearanceFeet, minDepth, maxDepth);
                combinedRequired = combinedRequired is { } current ? current.Union(singleRequired) : singleRequired;
                pairKeys.Add($"{source.Key}\n{host.Key}");
            }

            Box3D required = combinedRequired!.Value;
            // A clash that already has a GloryHole task keeps it: the bundled family is another category, so the old task
            // could not switch type and the search below (one family) would not see it, creating a duplicate.
            if (bundledTask && LoadGloryHoleSymbols(document, isWall) is { Length: > 0 } legacy && HasTaggedTask(document, legacy[0], pairKeys))
            {
                symbols = legacy;
                bundledTask = false;
                selectedSymbol = ResolveSelectedSymbol(symbols, isWall, primaryKind, primarySource, cleanSettings);
            }
            Level level = ResolveLevel(document, primaryHost);
            double sizeStepFeet = UnitManager.MmToFoot(cleanSettings.SizeStepMm);
            double elevationStepFeet = mode == ClashOpeningMode.Opening && !isWall
                ? 0
                : UnitManager.MmToFoot(cleanSettings.ElevationStepMm);
            double mergeGapFeet = UnitManager.MmToFoot(cleanSettings.MergeGapMm);

            var query = new ExistingTargetQuery(document, primaryHost, mode, symbols, pairKeys, frame, depth, required, mergeGapFeet, isWall);
            ExistingTargetMatch match = FindExistingTarget(query);
            ClashOpeningActionKind action = match.Action;
            Element? existingElement = match.ExistingElement;
            Box3D? existingBox = match.ExistingBox;
            bool preserveExistingBounds = existingBox is not null
                && (action == ClashOpeningActionKind.Merge || (action == ClashOpeningActionKind.Update && match.HasOtherPairs));
            Box3D effectiveRequired = preserveExistingBounds
                ? ClashOpeningSizing.ComputeMergedRequired(existingBox!.Value, required, minDepth, maxDepth)
                : required;

            Box3D sized = ClashOpeningSizing.Size(effectiveRequired, level.ProjectElevation, sizeStepFeet, elevationStepFeet, isWall);
            // Without the family (e.g. the 2023 wall family in older Revit) the mode falls back to a plain Revit opening;
            // an older native opening keeps being updated as a native opening.
            // Round only for a lone pipe whose section, drifting across the host, stays inside the square box's inscribed circle.
            HostedOpeningFamily? openingFamily = mode == ClashOpeningMode.Opening && existingElement is not Opening
                ? ClashOpeningHostedFamily.Resolve(document, isWall, preferRound: resolvedPairs.Count == 1
                    && action != ClashOpeningActionKind.Merge && !match.HasOtherPairs
                    && MeasurePipeDrift(primarySource, toOpening, depth.Max - depth.Min) is { } drift
                    && ClashOpeningSizing.AllowsRound(sized, effectiveRequired, drift.X, drift.Y, drift.CosTilt))
                : null;
            bool symbolChanged = mode == ClashOpeningMode.Task
                && existingElement is FamilyInstance existingTask
                && selectedSymbol is not null
                && existingTask.Symbol.Id != selectedSymbol.Id;
            bool levelChanged = mode == ClashOpeningMode.Task
                && existingElement is FamilyInstance existingLevelTask
                && existingLevelTask.LevelId != level.Id;

            if (!symbolChanged && !levelChanged && existingBox is { } existing && ClashOpeningSizing.Covers(existing, effectiveRequired))
            {
                if (action == ClashOpeningActionKind.Merge || match.HasOtherPairs || ClashOpeningSizing.MatchesBox(existing, sized))
                {
                    action = ClashOpeningActionKind.AlreadyCurrent;
                    sized = existing;
                }
            }

            string? warning = ClashOpeningGeometry.CheckHostBoundsWarning(hostBoxInFrame, sized);
            return new OpeningPlan(
                primaryHost,
                mode,
                action,
                isWall,
                frame,
                depth,
                level,
                slabOverhang,
                UnitManager.MmToFoot(maxClearanceMm),
                effectiveRequired,
                sized,
                pairKeys.ToArray(),
                symbols,
                selectedSymbol,
                existingElement,
                warning,
                openingFamily,
                bundledTask);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
        finally
        {
            extractedHost?.Dispose();
        }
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
            string familyName = TaskFamilyName(plan.IsWall);
            string missingMessage = $"Загрузите семейство GloryHole «{familyName}».";
            return new ClashOpeningPreview(
                issue,
                plan.IsWall,
                missingMessage,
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

        OverlaySegment[] segments = displayAction == ClashOpeningActionKind.AlreadyCurrent
            ? []
            : plan.OpeningFamily is { IsRound: true }
                ? ClashOpeningGeometry.BuildPreviewCylinderSegments(plan.Frame, plan.SizedBox)
                : ClashOpeningGeometry.BuildPreviewBoxSegments(plan.Frame, plan.SizedBox);

        return new ClashOpeningPreview(
            issue,
            plan.IsWall,
            ClashOpeningPresentation.FormatSummary(summaryInfo),
            ClashOpeningPresentation.FormatButtonLabel(displayAction, plan.Mode),
            CanExecute: displayAction != ClashOpeningActionKind.AlreadyCurrent,
            symbolNames,
            segments);
    }

    private static ExistingTargetMatch FindExistingTarget(ExistingTargetQuery query)
    {
        using Schema? schema = Schema.Lookup(_schemaId);
        using Transform toOpening = query.Frame.Inverse;
        var keySet = new HashSet<string>(query.PairKeys, StringComparer.Ordinal);

        if (query.Mode == ClashOpeningMode.Task)
        {
            if (query.Symbols.Length == 0)
            {
                return new ExistingTargetMatch(ClashOpeningActionKind.Create, null, null, HasOtherPairs: false);
            }

            ElementId familyId = query.Symbols[0].Family.Id;
            ElementId categoryId = query.Symbols[0].Category.Id;
            if (schema is not null && FindTaggedTask(query.Document, schema, familyId, categoryId, keySet) is var (taggedTask, hasOtherTaskPairs))
            {
                Box3D? taggedBox = ReadTaskBox(taggedTask, query.Frame, toOpening, query.IsWall);
                return new ExistingTargetMatch(ClashOpeningActionKind.Update, taggedTask, taggedBox, hasOtherTaskPairs);
            }

            return FindClosestMergeableTask(query, familyId, categoryId, toOpening);
        }

        if (schema is not null && FindTaggedOpening(query.Document, schema, query.Host.Element.Id, keySet) is var (taggedOpening, hasOtherOpeningPairs))
        {
            Box3D? taggedBox = ReadExistingOpeningBox(taggedOpening, query.Frame, toOpening, query.Depth, query.IsWall);
            return new ExistingTargetMatch(ClashOpeningActionKind.Update, taggedOpening, taggedBox, hasOtherOpeningPairs);
        }

        return FindClosestMergeableOpening(query, toOpening);
    }

    private static (FamilyInstance Element, bool HasOtherPairs)? FindTaggedTask(Document document, Schema schema, ElementId familyId, ElementId categoryId, HashSet<string> keySet)
    {
        using var storageFilter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(document);
        IEnumerable<FamilyInstance> candidates = collector
            .WherePasses(storageFilter)
            .OfClass(typeof(FamilyInstance))
            .OfCategoryId(categoryId)
            .Cast<FamilyInstance>()
            .Where(instance => instance.Symbol.Family.Id == familyId);
        return FindTaggedElement(candidates, schema, keySet);
    }

    private static (Element Element, bool HasOtherPairs)? FindTaggedOpening(Document document, Schema schema, ElementId hostId, HashSet<string> keySet)
    {
        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        using var storageFilter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(document);
        IEnumerable<Element> candidates = collector
            .WherePasses(classFilter)
            .WherePasses(storageFilter)
            .Where(element => IsOpeningOnHost(element, hostId));
        return FindTaggedElement(candidates, schema, keySet);
    }

    // GloryHole task families: not bundled, the model must already have them; used when the bundled task family is unavailable (before Revit 2023).
    private static string TaskFamilyName(bool isWall) => isWall ? "Пересечение_Стена_Прямоугольное" : "Пересечение_Плита_Прямоугольное";

    private const string BundledTaskFamily = "Задание на отверстие";
    // shortcut: axes guessed (width along the wall / plan X, height up, «Толщина» across the host); the measured body is checked against the required box, so a wrong guess rolls back instead of misplacing — fix the names here after a test placement.
    private static readonly string[] _bundledWidth = ["Ширина проема"];
    private static readonly string[] _bundledHeight = ["Высота проема"];
    private static readonly string[] _bundledThickness = ["Толщина"];

    /// <summary>In-plane drift of a straight pipe's axis across <paramref name="hostDepth"/>; null for anything else.</summary>
    private static (double X, double Y, double CosTilt)? MeasurePipeDrift(ClashOpeningElement source, Transform toOpening, double hostDepth)
    {
        if (source.Element is not Pipe { Location: LocationCurve { Curve: Line line } })
        {
            return null;
        }
        XYZ axis = toOpening.OfVector(source.ToProject?.OfVector(line.Direction) ?? line.Direction);
        double cosTilt = Math.Abs(axis.Z);
        return cosTilt <= Tolerance ? null : (axis.X / cosTilt * hostDepth, axis.Y / cosTilt * hostDepth, cosTilt);
    }

    private static bool IsBundledTask(FamilyInstance task) => task.Symbol.FamilyName == BundledTaskFamily;

    private static bool IsOpeningOnHost(Element element, ElementId hostId) =>
        element is Opening opening ? opening.Host?.Id == hostId : ClashOpeningHostedFamily.IsOnHost(element, hostId);

    private static Box3D? ReadExistingOpeningBox(Element element, Transform frame, Transform toOpening, (double Min, double Max) depth, bool isWall) => element switch
    {
        FamilyInstance instance => ClashOpeningHostedFamily.ReadBox(instance, frame, toOpening, depth),
        Opening opening => ReadOpeningBox(opening, toOpening, depth, isWall),
        _ => null,
    };

    private static ExistingTargetMatch FindClosestMergeableTask(ExistingTargetQuery query, ElementId familyId, ElementId categoryId, Transform toOpening)
    {
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(query.Frame, query.Required, query.MergeGapFeet + SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(query.Document);
        var tracker = new MergeCandidateTracker(query.Required, query.MergeGapFeet);

        foreach (FamilyInstance candidate in collector
            .OfCategoryId(categoryId)
            .OfClass(typeof(FamilyInstance))
            .WherePasses(bboxFilter)
            .Cast<FamilyInstance>())
        {
            if (candidate.Symbol.Family.Id != familyId || ReadTaskBox(candidate, query.Frame, toOpening, query.IsWall) is not { } existingBox)
            {
                continue;
            }
            tracker.Consider(candidate, existingBox);
        }

        return tracker.Result;
    }

    private static ExistingTargetMatch FindClosestMergeableOpening(ExistingTargetQuery query, Transform toOpening)
    {
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(query.Frame, query.Required, query.MergeGapFeet + SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(query.Document);
        var tracker = new MergeCandidateTracker(query.Required, query.MergeGapFeet);

        ElementId hostId = query.Host.Element.Id;
        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        foreach (Element candidate in collector
            .WherePasses(classFilter)
            .WherePasses(bboxFilter))
        {
            if (!IsOpeningOnHost(candidate, hostId) || ReadExistingOpeningBox(candidate, query.Frame, toOpening, query.Depth, query.IsWall) is not { } existingBox)
            {
                continue;
            }
            tracker.Consider(candidate, existingBox);
        }

        return tracker.Result;
    }

    private static (ElementId Id, string Message) ExecuteTask(Document document, OpeningPlan plan)
    {
        if (plan.SelectedSymbol is null && !plan.BundledTask)
        {
            string familyName = TaskFamilyName(plan.IsWall);
            throw new ClashOpeningException($"Загрузите в проект семейство задания GloryHole «{familyName}».");
        }

        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        var origin = new XYZ(
            (plan.SizedBox.MinX + plan.SizedBox.MaxX) / 2,
            plan.IsWall ? plan.SizedBox.MinY : (plan.SizedBox.MinY + plan.SizedBox.MaxY) / 2,
            plan.IsWall ? (plan.SizedBox.MinZ + plan.SizedBox.MaxZ) / 2 : plan.SizedBox.MaxZ);
        XYZ point = plan.Frame.OfPoint(origin);
        var placement = new Placement(point, plan.SizedBox.MaxX - plan.SizedBox.MinX, plan.SizedBox.MaxY - plan.SizedBox.MinY, plan.SizedBox.MaxZ - plan.SizedBox.MinZ);

        var allKeys = new List<string>(plan.PairKeys);
        if (plan.ExistingElement is FamilyInstance existingTask)
        {
            allKeys.InsertRange(0, ReadStoredPairKeys(existingTask, schema));
        }
        string pairData = ClashOpeningSizing.FormatStoredPairs(allKeys);
        string? preferredSymbolName = plan.SelectedSymbol?.Name;

        string transactionName = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Обновить задание на отверстие",
            ClashOpeningActionKind.Merge => "Объединить задания на отверстие",
            _ => "Создать задание на отверстие",
        };

        ElementId id = RunTransaction(document, transactionName, "Проверьте семейство и доступ на запись.", () =>
        {
            // The bundled family is loaded in this transaction, so a rejected task rolls the load back too.
            FamilySymbol symbol = plan.BundledTask ? LoadBundledTaskSymbol(document, preferredSymbolName) : plan.SelectedSymbol!;
            var context = new TaskUpdateContext(symbol, plan.Level, plan.SlabOverhang, pairData, placement, plan.SizedBox);
            using var subTransaction = new SubTransaction(document);
            if (subTransaction.Start() != TransactionStatus.Started)
            {
                throw new ClashOpeningException("Revit не смог начать вставку задания.");
            }

            FamilyInstance task = plan.ExistingElement is FamilyInstance existing
                ? UpdateTaskInstance(document, existing, plan.Host.Element, plan.Frame, context)
                : InsertTaskInstance(document, plan.Host.Element, plan.Frame, context);

            using Transform toOpening = plan.Frame.Inverse;
            Box3D? taskBox = ReadTaskBox(task, plan.Frame, toOpening, plan.IsWall);
            if (task.LevelId != context.Level.Id
                || taskBox is not { } actual
                || !ClashOpeningSizing.Covers(actual, plan.RequiredBox)
                || (IsBundledTask(task)
                    ? !ClashOpeningSizing.MatchesBox(actual, plan.SizedBox) // the measured body, so a wrong axis guess cannot pass as oversized
                    : ((LocationPoint)task.Location).Point.DistanceTo(placement.Point) > Tolerance || !MatchesDimensions(task, context)))
            {
                throw new ClashOpeningException("Задание отменено. После пересчёта проверьте тип семейства, его оси и параметры размеров.");
            }
            if (ClashOpeningGeometry.MeasureTask(task, toOpening) is not { } solidBox || !ClashOpeningSizing.Covers(solidBox, plan.RequiredBox))
            {
                throw new ClashOpeningException("Тело задания не покрывает требуемый габарит. Выберите семейство задания для этой конструкции.");
            }

            if (plan.ExistingElement is null && FindSpatialDuplicateTask(document, task, plan.Frame, actual, plan.IsWall) is { } duplicate)
            {
                string duplicateId = ElementIdHelper.GetRaw(duplicate.Id).ToString(CultureInfo.InvariantCulture);
                throw new ClashOpeningException($"Рядом уже есть совпадающее задание (ID {duplicateId}).");
            }

            using var entity = new Entity(schema);
            entity.Set(PairField, context.PairData);
            task.SetEntity(entity);

            if (subTransaction.Commit() != TransactionStatus.Committed)
            {
                throw new ClashOpeningException("Revit отменил изменение задания.");
            }
            return task.Id;
        });

        string dimensions = FormatDimensionsMm(placement.Width, placement.Height, placement.Thickness);
        string verb = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Задание обновлено",
            ClashOpeningActionKind.Merge => "Задания объединены",
            _ => "Задание создано",
        };
        _logger.LogInformation("Opening task {Action} succeeded: id={Id}, pairs={PairCount}", plan.Action, ElementIdHelper.GetRaw(id), plan.PairKeys.Length);
        return (id, $"{verb} (ID {ElementIdHelper.GetRaw(id)}), {dimensions}.");
    }

    private static (ElementId Id, string Message) ExecuteOpening(Document document, OpeningPlan plan)
    {
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        var allKeys = new List<string>(plan.PairKeys);
        if (plan.ExistingElement is { } existingOpening)
        {
            allKeys.InsertRange(0, ReadStoredPairKeys(existingOpening, schema));
        }
        string pairData = ClashOpeningSizing.FormatStoredPairs(allKeys);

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
                // BuildPlan drops the family when the existing element is a native opening, so here it is a hosted instance or nothing.
                created = ClashOpeningHostedFamily.Apply(document, plan.ExistingElement as FamilyInstance, plan.Host.Element, plan.Level, family, plan.Frame, plan.SizedBox, plan.Depth);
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
            Box3D? actualBox = ReadExistingOpeningBox(created, plan.Frame, toOpening, plan.Depth, plan.IsWall);
            if (actualBox is not { } actual || !ClashOpeningSizing.Covers(actual, plan.RequiredBox))
            {
                throw new ClashOpeningException("Revit создал проём меньшего габарита, чем требуется. Проверьте границы конструкции.");
            }

            using var entity = new Entity(schema);
            entity.Set(PairField, pairData);
            created.SetEntity(entity);
            return created.Id;
        });

        double width = plan.SizedBox.MaxX - plan.SizedBox.MinX;
        double height = plan.SizedBox.MaxY - plan.SizedBox.MinY;
        double thickness = plan.SizedBox.MaxZ - plan.SizedBox.MinZ;
        string dimensions = FormatDimensionsMm(width, height, thickness);
        string verb = plan.Action switch
        {
            ClashOpeningActionKind.Update => "Отверстие обновлено",
            ClashOpeningActionKind.Merge => "Отверстия объединены",
            _ => "Отверстие вырезано",
        };
        _logger.LogInformation("Opening cut {Action} succeeded: id={Id}, pairs={PairCount}", plan.Action, ElementIdHelper.GetRaw(id), plan.PairKeys.Length);
        return (id, $"{verb} (ID {ElementIdHelper.GetRaw(id)}), {dimensions}.");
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
            _logger.LogWarning(ex, "Revit rejected opening operation {TransactionName}", transactionName);
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }
            throw new ClashOpeningException($"Revit не смог выполнить операцию: {ex.Message}", ex);
        }
        catch
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }
            throw;
        }

        if (transaction.Commit() != TransactionStatus.Committed)
        {
            string reason = failures.Reason is { } text ? text : defaultFailureReason;
            throw new ClashOpeningException($"Revit отменил операцию. {reason}");
        }
        return id;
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

    private static FamilyInstance InsertTaskInstance(Document document, Element host, Transform frame, TaskUpdateContext context)
    {
        if (!context.Symbol.IsActive)
        {
            context.Symbol.Activate();
        }

        FamilyInstance task = document.Create.NewFamilyInstance(context.Placement.Point, context.Symbol, context.Level, StructuralType.NonStructural)
            ?? throw new ClashOpeningException("Revit не смог разместить выбранный тип семейства.");
        return ApplyTaskParametersAndTransform(document, task, host, frame, context);
    }

    private static FamilyInstance UpdateTaskInstance(Document document, FamilyInstance task, Element host, Transform frame, TaskUpdateContext context)
    {
        if (task.Symbol.Id != context.Symbol.Id)
        {
            if (!context.Symbol.IsActive)
            {
                context.Symbol.Activate();
            }
            task.Symbol = context.Symbol;
        }
        if (task.LevelId != context.Level.Id)
        {
            Parameter? levelParam = task.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM);
            if (levelParam is { StorageType: StorageType.ElementId, IsReadOnly: false })
            {
                _ = levelParam.Set(context.Level.Id);
            }
        }
        return ApplyTaskParametersAndTransform(document, task, host, frame, context);
    }

    private static FamilyInstance ApplyTaskParametersAndTransform(Document document, FamilyInstance task, Element host, Transform frame, TaskUpdateContext context)
    {
        if (IsBundledTask(task))
        {
            return ApplyBundledTask(document, task, host, frame, context);
        }

        SetLength(task, _widthId, context.Placement.Width, "Ширина");
        SetLength(task, _heightId, context.Placement.Height, "Высота");
        SetLength(task, _thicknessId, context.Placement.Thickness, "Толщина");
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

        AlignFacing(document, task, host, frame, context.Placement.Point);
        SetLength(task, _baseLevelId, context.Level.Elevation, "Базовый уровень");
        SetLength(task, _offsetId, context.Placement.Point.Z - context.Level.ProjectElevation - context.SlabOverhang, "Смещение");
        SetLoadBearing(task, host);
        document.Regenerate();
        return task;
    }

    // Wall and slab tasks share the bundled family; its depth across the host is «Толщина», so one type fits both.
    private static FamilyInstance ApplyBundledTask(Document document, FamilyInstance task, Element host, Transform frame, TaskUpdateContext context)
    {
        Box3D box = context.Box;
        bool isWall = host is Wall;
        ClashOpeningHostedFamily.SetLength(task, _bundledWidth, box.MaxX - box.MinX);
        ClashOpeningHostedFamily.SetLength(task, _bundledHeight, isWall ? box.MaxY - box.MinY : box.MaxZ - box.MinZ);
        ClashOpeningHostedFamily.SetLength(task, _bundledThickness, isWall ? box.MaxZ - box.MinZ : box.MaxY - box.MinY);
        document.Regenerate();
        AlignFacing(document, task, host, frame, context.Placement.Point);
        document.Regenerate();

        // The insertion point inside the family is unknown, so the measured body is moved onto the target box centre.
        using Transform toOpening = frame.Inverse;
        Box3D body = ClashOpeningGeometry.MeasureTask(task, toOpening)
            ?? throw new ClashOpeningException($"У семейства «{BundledTaskFamily}» нет объёмного тела.");
        XYZ shift = frame.OfVector(new XYZ(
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

    /// <summary>The bundled task family when the plugin ships it or the model has it (symbols empty until it is loaded on execution), otherwise GloryHole.</summary>
    private static (FamilySymbol[] Symbols, bool Bundled) LoadSymbols(Document document, bool isWall)
    {
        if (ClashOpeningFamilies.FindFamily(document, BundledTaskFamily) is { } bundled)
        {
            return (SymbolsOf(document, bundled), true);
        }
        return ClashOpeningFamilies.IsBundled(BundledTaskFamily) ? ([], true) : (LoadGloryHoleSymbols(document, isWall), false);
    }

    private static FamilySymbol[] LoadGloryHoleSymbols(Document document, bool isWall)
    {
        string familyName = TaskFamilyName(isWall);
        using var collector = new FilteredElementCollector(document);
        return collector
            .OfClass(typeof(FamilySymbol))
            .OfCategory(BuiltInCategory.OST_GenericModel)
            .Cast<FamilySymbol>()
            .Where(symbol => symbol.FamilyName == familyName && symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased)
            .OrderBy(symbol => symbol.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static bool HasTaggedTask(Document document, FamilySymbol sample, IEnumerable<string> pairKeys)
    {
        using Schema? schema = Schema.Lookup(_schemaId);
        return schema is not null
            && FindTaggedTask(document, schema, sample.Family.Id, sample.Category.Id, new HashSet<string>(pairKeys, StringComparer.Ordinal)) is not null;
    }

    private static FamilySymbol[] SymbolsOf(Document document, Family family) =>
        [.. family.GetFamilySymbolIds()
            .Select(id => id.ToElement<FamilySymbol>(document)!)
            .OrderBy(symbol => symbol.Name, StringComparer.CurrentCultureIgnoreCase)];

    private static FamilySymbol LoadBundledTaskSymbol(Document document, string? preferredName)
    {
        Family family = ClashOpeningFamilies.EnsureLoaded(document, BundledTaskFamily)
            ?? throw new ClashOpeningException($"Загрузите семейство задания «{BundledTaskFamily}».");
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
        Parameter? bearing = task.get_Parameter(_loadBearingId);
        if (bearing is { StorageType: StorageType.Integer, IsReadOnly: false })
        {
            BuiltInParameter structural = host is Wall ? BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT : BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL;
            _ = bearing.Set(host.get_Parameter(structural)?.AsInteger() == 1 ? 1 : 0);
        }
    }

    private static double ReadLength(FamilyInstance task, Guid id) =>
        task.get_Parameter(id) is { StorageType: StorageType.Double } parameter ? parameter.AsDouble() : double.NaN;

    private static bool MatchesDimensions(FamilyInstance task, TaskUpdateContext context)
    {
        double offset = context.Placement.Point.Z - context.Level.ProjectElevation - context.SlabOverhang;
        return Math.Abs(ReadLength(task, _widthId) - context.Placement.Width) <= Tolerance
            && Math.Abs(ReadLength(task, _heightId) - context.Placement.Height) <= Tolerance
            && Math.Abs(ReadLength(task, _thicknessId) - context.Placement.Thickness) <= Tolerance
            && Math.Abs(ReadLength(task, _baseLevelId) - context.Level.Elevation) <= Tolerance
            && Math.Abs(ReadLength(task, _offsetId) - offset) <= Tolerance;
    }

    private static Box3D? ReadTaskBox(FamilyInstance task, Transform frame, Transform toOpening, bool isWall)
    {
        if (task.Location is not LocationPoint point)
        {
            return null;
        }
        using Transform transform = task.GetTransform();
        XYZ facing = isWall ? frame.BasisZ : frame.BasisY;
        if (task.HandOrientation.CrossProduct(frame.BasisX).GetLength() > Tolerance
            || task.FacingOrientation.CrossProduct(facing).GetLength() > Tolerance
            || !transform.BasisZ.IsAlmostEqualTo(XYZ.BasisZ, Tolerance))
        {
            return null;
        }

        if (IsBundledTask(task))
        {
            return ClashOpeningGeometry.MeasureTask(task, toOpening);
        }

        double width = ReadLength(task, _widthId);
        double height = ReadLength(task, _heightId);
        double thickness = ReadLength(task, _thicknessId);
        if (!(width > 0 && height > 0 && thickness > 0))
        {
            return null;
        }
        XYZ local = toOpening.OfPoint(point.Point);
        double minY = isWall ? local.Y : local.Y - height / 2;
        double minZ = isWall ? local.Z - thickness / 2 : local.Z - thickness;
        return new Box3D(local.X - width / 2, minY, minZ, local.X + width / 2, minY + height, minZ + thickness);
    }

    private static Box3D? ReadOpeningBox(Opening opening, Transform toOpening, (double Min, double Max) depth, bool isWall)
    {
        if (isWall)
        {
            if (!opening.IsRectBoundary || opening.BoundaryRect is not { Count: >= 2 } rect)
            {
                return null;
            }
            XYZ a = toOpening.OfPoint(rect[0]);
            XYZ b = toOpening.OfPoint(rect[1]);
            return new Box3D(
                Math.Min(a.X, b.X),
                Math.Min(a.Y, b.Y),
                depth.Min,
                Math.Max(a.X, b.X),
                Math.Max(a.Y, b.Y),
                depth.Max);
        }

        using CurveArray? curves = opening.BoundaryCurves;
        if (curves is not { Size: 4 })
        {
            return null;
        }

        var endpoints = new (double X, double Y, double Z)[8];
        int xAlignedCount = 0;
        int yAlignedCount = 0;
        int idx = 0;

        foreach (Curve curve in curves)
        {
            using (curve)
            {
                if (curve is not Line { IsBound: true } line)
                {
                    return null;
                }

                XYZ start = toOpening.OfPoint(line.GetEndPoint(0));
                XYZ end = toOpening.OfPoint(line.GetEndPoint(1));
                double dx = Math.Abs(end.X - start.X);
                double dy = Math.Abs(end.Y - start.Y);
                if (dx <= Tolerance && dy > Tolerance)
                {
                    yAlignedCount++;
                }
                else if (dy <= Tolerance && dx > Tolerance)
                {
                    xAlignedCount++;
                }
                else
                {
                    return null;
                }

                endpoints[idx++] = (start.X, start.Y, depth.Min);
                endpoints[idx++] = (end.X, end.Y, depth.Max);
            }
        }

        if (xAlignedCount != 2 || yAlignedCount != 2)
        {
            return null;
        }

        Box3D raw = Box3D.FromPoints(endpoints);
        if (raw.MaxX - raw.MinX <= Tolerance || raw.MaxY - raw.MinY <= Tolerance)
        {
            return null;
        }
        foreach ((double x, double y, _) in endpoints)
        {
            bool onX = Math.Abs(x - raw.MinX) <= Tolerance || Math.Abs(x - raw.MaxX) <= Tolerance;
            bool onY = Math.Abs(y - raw.MinY) <= Tolerance || Math.Abs(y - raw.MaxY) <= Tolerance;
            if (!onX || !onY)
            {
                return null;
            }
        }
        return new Box3D(raw.MinX, raw.MinY, depth.Min, raw.MaxX, raw.MaxY, depth.Max);
    }

    private static FamilyInstance? FindSpatialDuplicateTask(Document document, FamilyInstance task, Transform frame, Box3D actual, bool isWall)
    {
        using Transform toOpening = frame.Inverse;
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(frame, actual, SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(document);

        ElementId familyId = task.Symbol.Family.Id;
        var position = (LocationPoint)task.Location;
        foreach (FamilyInstance candidate in collector
            .OfCategoryId(task.Category.Id)
            .OfClass(typeof(FamilyInstance))
            .WherePasses(bboxFilter)
            .Cast<FamilyInstance>())
        {
            if (candidate.Id == task.Id
                || candidate.Symbol.Family.Id != familyId
                || ReadTaskBox(candidate, frame, toOpening, isWall) is not { } existing)
            {
                continue;
            }
            if (ClashOpeningSizing.Covers(existing, actual) || ((LocationPoint)candidate.Location).Point.DistanceTo(position.Point) <= Tolerance)
            {
                return candidate;
            }
        }
        return null;
    }

    private static (T Element, bool HasOtherPairs)? FindTaggedElement<T>(IEnumerable<T> candidates, Schema schema, HashSet<string> pairKeys) where T : Element
    {
        foreach (T candidate in candidates)
        {
            IReadOnlyList<string> storedKeys = ReadStoredPairKeys(candidate, schema);
            bool matched = false;
            bool hasOther = false;
            foreach (string storedKey in storedKeys)
            {
                if (pairKeys.Contains(storedKey))
                {
                    matched = true;
                }
                else
                {
                    hasOther = true;
                }
            }
            if (matched)
            {
                return (candidate, hasOther);
            }
        }
        return null;
    }

    private static IReadOnlyList<string> ReadStoredPairKeys(Element element, Schema schema)
    {
        using Entity entity = element.GetEntity(schema);
        return entity.IsValid()
            ? ClashOpeningSizing.ParseStoredPairs(entity.Get<string>(PairField))
            : [];
    }

    private static Schema CreateSchema()
    {
        using SchemaBuilder builder = ClashStorage.CreatePublicSchemaBuilder(_schemaId, "RevitBIMFusionClashOpeningTask");
        using FieldBuilder pair = builder.AddSimpleField(PairField, typeof(string));
        return builder.Finish();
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
