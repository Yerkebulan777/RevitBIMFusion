using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>
/// Removes a clash of a local basic wall with a wall or floor: two elements of the active model are joined first;
/// a linked construction, or a refused join, leaves the wall to <see cref="ClashWallTrimTask"/>.
/// </summary>
internal static class ClashWallJoinTask
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashWallJoinTask));

    /// <summary>Two constructions, one of them a wall that can be joined or trimmed.</summary>
    public static bool CanFix(ClashOpeningElement first, ClashOpeningElement second) =>
        first.Element is Wall or Floor && second.Element is Wall or Floor
        && (IsLocalBasicWall(first) || IsLocalBasicWall(second));

    public static ClashOpeningPreview BuildPreview(ClashIssue issue, ClashOpeningElement first, ClashOpeningElement second)
    {
        using ExtractedElementGeometry a = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(first.Element, first.ToProject);
        using ExtractedElementGeometry b = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(second.Element, second.ToProject);
        return CommonVolume(a, b) <= ClashOpeningGeometry.MinimumIntersectionVolume
            ? Preview(issue, "Элементы уже не пересекаются.", canExecute: false)
            : Preview(issue, "Стена с конструкцией · геометрия объединится или стена будет подрезана");
    }

    /// <summary>Fixes the clash the user picked. The auto-fix groups do not apply, as with a single opening.</summary>
    public static ClashOpeningExecutionResult ExecuteSingle(UIDocument uiDocument, OpeningPlanRequest request, ClashIssue issue)
    {
        (ClashOpeningElement first, ClashOpeningElement second) = request.Pairs[0];
        ClashAutoFixExecutionResult result = Execute(
            uiDocument.Document, first, second, groups: null, request.Settings.Sanitize(), request.Clash);
        bool succeeded = result.Outcome is not (ClashAutoFixOutcome.Skipped or ClashAutoFixOutcome.Failed);
        _logger.Log(succeeded ? LogLevel.Information : LogLevel.Warning,
            "Clash {Clash}: single wall fix outcome={Outcome}, message={Message}", request.Clash, result.Outcome, result.Message);
        if (result.ElementId is { } id)
        {
            uiDocument.Selection.SetElementIds([id]);
        }
        uiDocument.RefreshActiveView();

        ClashMessageSeverity severity = succeeded ? ClashMessageSeverity.Info
            : result.Outcome == ClashAutoFixOutcome.Failed ? ClashMessageSeverity.Error : ClashMessageSeverity.Warning;
        // After a failed rollback the wall must be checked by hand before another try.
        return new ClashOpeningExecutionResult(succeeded, result.Message,
            Preview(issue, result.Message, canExecute: !succeeded && !result.Abort, severity), ElementId: result.ElementId)
        {
            IntersectionRemoved = succeeded,
        };
    }

    public static ClashAutoFixExecutionResult Execute(
        Document document, ClashOpeningElement first, ClashOpeningElement second, ClashWallGroupSettings? groups,
        ClashOpeningSettings settings, string clash)
    {
        ClashAutoFixExecutionResult result = JoinOrTrim(document, first, second, groups, settings, clash);
        // The status of a construction pair is written only after every layer is verified clear, in task mode too.
        return result with
        {
            RequiresClearCheck = result.Outcome
                is ClashAutoFixOutcome.Joined or ClashAutoFixOutcome.Trimmed or ClashAutoFixOutcome.AlreadyCurrent,
        };
    }

    private static bool IsLocalBasicWall(ClashOpeningElement item) =>
        item is { Link: null, Element: Wall { WallType.Kind: WallKind.Basic } };

    private static ClashOpeningPreview Preview(
        ClashIssue issue, string summary, bool canExecute = true, ClashMessageSeverity severity = ClashMessageSeverity.Info) =>
        new(issue, IsWall: true, summary, "Исправить стену", canExecute, [], [], severity, IsWallFix: true);

    private static ClashAutoFixExecutionResult JoinOrTrim(
        Document document, ClashOpeningElement first, ClashOpeningElement second, ClashWallGroupSettings? groups,
        ClashOpeningSettings settings, string clash)
    {
        if (first.Element is Wall { IsStackedWallMember: true } || second.Element is Wall { IsStackedWallMember: true })
        {
            return Skipped("Часть составной стены: объедините вручную.");
        }

        // The wall that may change comes first.
        (ClashOpeningElement own, ClashOpeningElement other) =
            IsLocalBasicWall(first) ? (first, second) : (second, first);
        var wall = (Wall)own.Element;
        if (!IsLocalBasicWall(other) && other is not { Link: null, Element: Floor })
        {
            return ClashWallTrimTask.Execute(document, wall, other, groups, settings, clash);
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
                    return Skipped("Дубликат стены: удалите лишнюю вручную.");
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
            ClashAutoFixExecutionResult trim = ClashWallTrimTask.Execute(document, yielding,
                new ClashOpeningElement(yielding.Id == wall.Id ? other.Element : wall), groups, settings, clash);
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
        groups.ClassifyPrefix(host is Floor ? ClashHostKind.Floor : ClashHostKind.Wall,
            ClashWallPrefix.Extract(ClashWallScanHandler.ReadMark(host)));

    // Null when either element has no solid-only geometry to compare.
    private static (double Common, double First, double Second)? Measure(Element first, Element second)
    {
        using ExtractedElementGeometry a = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(first);
        using ExtractedElementGeometry b = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(second);
        return CommonVolume(a, b) is { } common
            ? (common, a.Solids.Sum(solid => Math.Abs(solid.Volume)), b.Solids.Sum(solid => Math.Abs(solid.Volume)))
            : null;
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

        var pieces = new List<Solid>();
        try
        {
            foreach (Solid left in a.Solids)
            {
                foreach (Solid right in b.Solids)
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
