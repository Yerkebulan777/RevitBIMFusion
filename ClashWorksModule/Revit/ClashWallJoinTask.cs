using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>One wall pair to fix. <paramref name="Groups"/> is null for a press: the auto-fix groups do not apply.</summary>
internal sealed record ClashWallFixRequest(Document Document, ClashOpeningElement First, ClashOpeningElement Second, ClashWallGroupSettings? Groups, ClashOpeningSettings Settings, string Clash)
{
    /// <summary>Type name of the linked element from the report; empty for a pair inside the project model.</summary>
    public string ElementType { get; init; } = "";
}

/// <summary>
/// Removes a clash of a local basic wall with a wall or floor: two elements of the active model are joined first;
/// a linked construction, or a refused join, leaves the wall to <see cref="ClashWallTrimTask"/>.
/// </summary>
internal static class ClashWallJoinTask
{
    private const string DuplicateText = "Дубликат стены: удалите лишнюю вручную.";
    private const string StackedText = "Часть составной стены: объедините вручную.";
    private const string UncheckedText = "Изменение стены не удалось отменить: проверьте стену и перезапустите Revit.";

    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashWallJoinTask));

    /// <summary>Two constructions, one of them a wall that can be joined or trimmed.</summary>
    public static bool CanFix(ClashOpeningElement first, ClashOpeningElement second) =>
        first.Element is Wall or Floor && second.Element is Wall or Floor
        && (IsLocalBasicWall(first) || IsLocalBasicWall(second));

    public static ClashOpeningPreview BuildPreview(OpeningPreviewRequest request)
    {
        if (IsUnchecked(request.First, request.Second))
        {
            return Preview(request.Issue, UncheckedText, canExecute: false, ClashMessageSeverity.Error);
        }

        ClashOpeningSettings settings = request.Settings.Sanitize();
        string possible = $"Стена с конструкцией · геометрия объединится или стена будет подрезана не глубже {settings.MaxTrimMm} мм";
        var extracted = new List<ExtractedElementGeometry>(2);
        try
        {
            // What cannot be measured here is left to the press, which reports why.
            if (SolidsOf(request.First, request.PreExtracted, extracted) is not { } first
                || SolidsOf(request.Second, request.PreExtracted, extracted) is not { } second
                || Intersect(first, second) is not { } pieces)
            {
                return Preview(request.Issue, possible);
            }

            try
            {
                double common = pieces.Sum(piece => Math.Abs(piece.Volume));
                string? refusal = common <= ClashOpeningGeometry.MinimumIntersectionVolume
                    ? "Элементы уже не пересекаются."
                    : Refusal(request, settings, (common, TotalVolume(first), TotalVolume(second)), pieces);
                ClashOpeningPreview preview = refusal is null
                    ? Preview(request.Issue, possible)
                    : Preview(request.Issue, refusal, canExecute: false);
                return preview;
            }
            finally
            {
                pieces.ForEach(piece => piece.Dispose());
            }
        }
        finally
        {
            extracted.ForEach(geometry => geometry.Dispose());
        }
    }

    /// <summary>Fixes the clash the user picked. The auto-fix groups do not apply, as with a single opening.</summary>
    public static ClashOpeningExecutionResult ExecuteSingle(UIDocument uiDocument, OpeningPlanRequest request, ClashIssue issue)
    {
        (ClashOpeningElement first, ClashOpeningElement second) = request.Pairs[0];
        var wallFix = new ClashWallFixRequest(uiDocument.Document, first, second, Groups: null, request.Settings.Sanitize(), request.Clash);
        ClashAutoFixExecutionResult result = Execute(wallFix);
        bool succeeded = result.Outcome is not (ClashAutoFixOutcome.Skipped or ClashAutoFixOutcome.Failed);
        // A join or a trim has written its own line already.
        if (result.Outcome is not (ClashAutoFixOutcome.Joined or ClashAutoFixOutcome.Trimmed))
        {
            LogLevel level = succeeded ? LogLevel.Information : LogLevel.Warning;
            _logger.Log(level, "Clash {Clash}: single wall fix outcome={Outcome}, message={Message}", request.Clash, result.Outcome, result.Message);
        }
        if (result.ElementId is { } id)
        {
            uiDocument.Selection.SetElementIds([id]);
        }
        uiDocument.RefreshActiveView();

        ClashMessageSeverity severity = ClashMessageSeverity.Info;
        if (!succeeded)
        {
            severity = result.Outcome == ClashAutoFixOutcome.Failed ? ClashMessageSeverity.Error : ClashMessageSeverity.Warning;
        }
        // After a failed rollback the wall must be checked by hand before another try.
        bool canRetry = !succeeded && !result.Abort;
        ClashOpeningPreview preview = Preview(issue, result.Message, canRetry, severity);
        return new ClashOpeningExecutionResult(succeeded, result.Message, preview, ElementId: result.ElementId)
        {
            IntersectionRemoved = succeeded,
        };
    }

    public static ClashAutoFixExecutionResult Execute(ClashWallFixRequest request)
    {
        ClashAutoFixExecutionResult result = JoinOrTrim(request);
        // The status of a construction pair is written only after every layer is verified clear, in task mode too.
        bool requiresClearCheck = result.Outcome
            is ClashAutoFixOutcome.Joined or ClashAutoFixOutcome.Trimmed or ClashAutoFixOutcome.AlreadyCurrent;
        return result with { RequiresClearCheck = requiresClearCheck };
    }

    private static bool IsLocalBasicWall(ClashOpeningElement item) =>
        item is { Link: null, Element: Wall { WallType.Kind: WallKind.Basic } };

    // Geometry of the active model that Revit can join with a wall; anything else leaves the wall to be trimmed.
    private static bool IsJoinable(ClashOpeningElement item) =>
        IsLocalBasicWall(item) || item is { Link: null, Element: Floor };

    private static bool IsUnchecked(ClashOpeningElement first, ClashOpeningElement second) =>
        ClashWallProfileTask.RollbackFailed(first.Element) || ClashWallProfileTask.RollbackFailed(second.Element);

    private static bool IsStacked(ClashOpeningElement first, ClashOpeningElement second) =>
        first.Element is Wall { IsStackedWallMember: true } || second.Element is Wall { IsStackedWallMember: true };

    // The wall that may change comes first.
    private static (ClashOpeningElement Own, ClashOpeningElement Other) WallFirst(ClashOpeningElement first, ClashOpeningElement second) =>
        IsLocalBasicWall(first) ? (first, second) : (second, first);

    // Why the press would refuse, as far as the preview can tell; null when it would not.
    private static string? Refusal(OpeningPreviewRequest request, ClashOpeningSettings settings, (double Common, double First, double Second) volumes, List<Solid> overlap)
    {
        if (IsStacked(request.First, request.Second))
        {
            return StackedText;
        }
        (ClashOpeningElement own, ClashOpeningElement other) = WallFirst(request.First, request.Second);
        if (!IsJoinable(other))
        {
            return ClashWallTrimTask.PreviewRefusal((Wall)own.Element, other, overlap, settings);
        }

        bool duplicate = other.Element is Wall
            && ClashWallJoinRules.IsDuplicate(volumes.Common, volumes.First, volumes.Second, settings.DuplicatePercent);
        return duplicate ? DuplicateText : null;
    }

    // Reuses what the zoom extracted. Null when the element has no solid-only geometry.
    private static IReadOnlyList<Solid>? SolidsOf(ClashOpeningElement item, PreExtractedClashSolids? cache, List<ExtractedElementGeometry> extracted)
    {
        if (cache is not null && cache.TryGet(item.Element, out IReadOnlyList<Solid> cached, out bool cachedHasMeshes))
        {
            return cached.Count == 0 || cachedHasMeshes ? null : cached;
        }

        ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(item.Element, item.ToProject);
        extracted.Add(geometry);
        return geometry.Solids.Count == 0 || geometry.Meshes.Count != 0 ? null : geometry.Solids;
    }

    private static double TotalVolume(IReadOnlyList<Solid> solids) => solids.Sum(solid => Math.Abs(solid.Volume));

    private static ClashOpeningPreview Preview(ClashIssue issue, string summary, bool canExecute = true, ClashMessageSeverity severity = ClashMessageSeverity.Info) =>
        new(issue, IsWall: true, summary, "Исправить стену", canExecute, [], [], severity, ClashPreviewKind.WallFix);

    private static ClashAutoFixExecutionResult JoinOrTrim(ClashWallFixRequest request)
    {
        (Document document, ClashOpeningElement first, ClashOpeningElement second, ClashWallGroupSettings? groups, ClashOpeningSettings settings, string clash) = request;
        if (IsUnchecked(first, second))
        {
            return Skipped(UncheckedText);
        }
        if (IsStacked(first, second))
        {
            return Skipped(StackedText);
        }

        // The wall that may change comes first.
        (ClashOpeningElement own, ClashOpeningElement other) = WallFirst(first, second);
        var wall = (Wall)own.Element;
        if (!IsJoinable(other))
        {
            return ClashWallTrimTask.Execute(request with { First = own, Second = other });
        }

        try
        {
            if (Measure(wall, other.Element) is not { } volumes)
            {
                return Skipped("Не удалось проверить объёмную геометрию.");
            }
            if (volumes.Common <= ClashOpeningGeometry.MinimumIntersectionVolume)
            {
                return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.AlreadyCurrent, "Элементы уже не пересекаются.");
            }

            bool joined = JoinGeometryUtils.AreElementsJoined(document, wall, other.Element);
            (Element cutting, Element cut) = (other.Element, wall);
            if (other.Element is Wall otherWall)
            {
                if (ClashWallJoinRules.IsDuplicate(volumes.Common, volumes.First, volumes.Second, settings.DuplicatePercent))
                {
                    return Skipped(DuplicateText);
                }
                bool firstCuts = ClashWallJoinRules.FirstCuts(
                    wall.Width,
                    otherWall.Width,
                    joined ? JoinGeometryUtils.IsCuttingElementInJoin(document, wall, otherWall) : null,
                    ElementIdHelper.GetRaw(wall.Id),
                    ElementIdHelper.GetRaw(otherWall.Id));
                (cutting, cut) = firstCuts ? (wall, otherWall) : (otherWall, (Element)wall);
            }

            if (groups is not null && !ClashWallJoinRules.CanJoin(Classify(groups, cutting), Classify(groups, cut)))
            {
                return Skipped("Группы не позволяют объединить пару: уступающая стена должна быть в «Авто».");
            }

            string refusal;
            try
            {
                if (Join(document, cutting, cut, joined))
                {
                    _logger.LogInformation("Clash {Clash}: joined: cutting={Cutting}, cut={Cut}",
                        clash, ElementIdHelper.GetRaw(cutting.Id), ElementIdHelper.GetRaw(cut.Id));
                    return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.Joined, "Геометрия объединена.", cut.Id);
                }
                refusal = "После объединения пересечение осталось, изменение отменено.";
            }
            catch (Exception ex) when (ex is ClashOpeningException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                _logger.LogWarning(ex, "Clash {Clash}: not joined: {Reason}; {Details}",
                    clash, ex.Message, (ex as ClashOpeningException)?.Details);
                refusal = "Revit не объединил геометрию.";
            }

            var yielding = (Wall)cut;
            var cutter = new ClashOpeningElement(yielding.Id == wall.Id ? other.Element : wall);
            ClashAutoFixExecutionResult trim = ClashWallTrimTask.Execute(request with { First = new ClashOpeningElement(yielding), Second = cutter });
            return trim.Outcome == ClashAutoFixOutcome.Skipped
                ? trim with { Message = $"{refusal} {trim.Message}" }
                : trim;
        }
        catch (Exception ex) when (ex is ClashOpeningException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            _logger.LogWarning(ex, "Clash {Clash}: not joined: {Reason}", clash, ex.Message);
            return Skipped(ex is ClashOpeningException ? ex.Message : "Не удалось объединить геометрию.");
        }

        static ClashAutoFixExecutionResult Skipped(string reason) => new(ClashAutoFixOutcome.Skipped, reason);
    }

    // True when the join removed the common volume; it is rolled back otherwise.
    private static bool Join(Document document, Element cutting, Element cut, bool joined) =>
        ClashOpeningTransaction.RunTransaction(
            document,
            "Объединение геометрии",
            "Revit не объединил геометрию.",
            () =>
            {
                if (!joined)
                {
                    JoinGeometryUtils.JoinGeometry(document, cutting, cut);
                }
                if (!JoinGeometryUtils.IsCuttingElementInJoin(document, cutting, cut))
                {
                    JoinGeometryUtils.SwitchJoinOrder(document, cutting, cut);
                }
                document.Regenerate();
                return Measure(cutting, cut) is { } after && after.Common <= ClashOpeningGeometry.MinimumIntersectionVolume
                    ? cut.Id
                    : null;
            },
            // A door or window that stops cutting its wall is only a warning to Revit.
            rollBackCutFailures: true) is not null;

    private static ClashWallGroup Classify(ClashWallGroupSettings groups, Element host) =>
        groups.Classify(new(host is Floor ? ClashHostKind.Floor : ClashHostKind.Wall,
            ClashWallPrefix.Extract(ClashWallScanHandler.ReadMark(host))));

    // Null when either element has no solid-only geometry to compare.
    private static (double Common, double First, double Second)? Measure(Element first, Element second)
    {
        using ExtractedElementGeometry a = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(first);
        using ExtractedElementGeometry b = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(second);
        if (CommonVolume(a, b) is not { } common)
        {
            return null;
        }
        return (common, TotalVolume(a.Solids), TotalVolume(b.Solids));
    }

    private static double? CommonVolume(ExtractedElementGeometry a, ExtractedElementGeometry b)
    {
        if (Overlap(a, b) is not { } pieces)
        {
            return null;
        }

        double common = 0;
        foreach (Solid piece in pieces)
        {
            common += Math.Abs(piece.Volume);
            piece.Dispose();
        }
        return common;
    }

    /// <summary>
    /// The common solids of two elements, for the caller to dispose. Null when either has no solid-only geometry
    /// or Revit cannot compare them.
    /// </summary>
    internal static List<Solid>? Overlap(ExtractedElementGeometry a, ExtractedElementGeometry b)
    {
        if (a.Solids.Count == 0 || b.Solids.Count == 0 || a.Meshes.Count != 0 || b.Meshes.Count != 0)
        {
            return null;
        }
        return Intersect(a.Solids, b.Solids);
    }

    private static List<Solid>? Intersect(IReadOnlyList<Solid> first, IReadOnlyList<Solid> second)
    {
        var pieces = new List<Solid>();
        try
        {
            foreach (Solid left in first)
            {
                foreach (Solid right in second)
                {
                    pieces.Add(BooleanOperationsUtils.ExecuteBooleanOperation(left, right, BooleanOperationsType.Intersect));
                }
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Solids cannot be compared");
            pieces.ForEach(piece => piece.Dispose());
            return null;
        }
        return pieces;
    }
}
