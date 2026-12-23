using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>Joins the geometry of two clashing walls of the active model in one transaction.</summary>
internal static class ClashWallJoinTask
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashWallJoinTask));

    public static ClashAutoFixExecutionResult Execute(
        Document document, Wall first, Wall second, ClashWallGroupSettings? settings, ClashOpeningSettings limits, string clash)
    {
        if (first.IsStackedWallMember || second.IsStackedWallMember)
        {
            return Skipped("Часть составной стены: объедините вручную.");
        }

        try
        {
            if (Measure(first, second) is not { } volumes)
            {
                return Skipped("Не удалось проверить объёмную геометрию стен.");
            }
            if (volumes.Common <= ClashOpeningGeometry.MinimumIntersectionVolume)
            {
                return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.AlreadyCurrent, "Стены уже не пересекаются.");
            }
            if (ClashWallJoinRules.IsDuplicate(volumes.Common, volumes.First, volumes.Second, limits.DuplicatePercent))
            {
                return Skipped("Дубликат стены: удалите лишнюю вручную.");
            }

            bool joined = JoinGeometryUtils.AreElementsJoined(document, first, second);
            bool firstCuts = ClashWallJoinRules.FirstCuts(
                first.Width,
                second.Width,
                joined ? JoinGeometryUtils.IsCuttingElementInJoin(document, first, second) : null,
                ElementIdHelper.GetRaw(first.Id),
                ElementIdHelper.GetRaw(second.Id));
            (Wall cutting, Wall cut) = firstCuts ? (first, second) : (second, first);

            if (settings is not null)
            {
                ClashWallGroup cuttingGroup = Classify(settings, cutting);
                ClashWallGroup cutGroup = Classify(settings, cut);
                if (!ClashWallJoinRules.CanJoin(cuttingGroup, cutGroup))
                {
                    return Skipped("Группы стен не позволяют объединить пару: уступающая стена должна быть в «Авто».");
                }
            }

            ElementId? id = ClashOpeningTransaction.RunTransaction(
                document,
                "Объединение стен",
                "Revit не объединил стены.",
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
                    return Measure(first, second) is { } after && after.Common <= ClashOpeningGeometry.MinimumIntersectionVolume
                        ? cut.Id
                        : null;
                },
                // A door or window that stops cutting its wall is only a warning to Revit.
                rollBackCutFailures: true);

            if (id is null)
            {
                return Skipped("После объединения пересечение осталось или не проверяется, изменение отменено.");
            }

            _logger.LogInformation("Clash {Clash}: walls joined: cutting={Cutting}, cut={Cut}",
                clash, ElementIdHelper.GetRaw(cutting.Id), ElementIdHelper.GetRaw(cut.Id));
            return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.Joined, "Геометрия объединена.", id);
        }
        catch (Exception ex) when (ex is ClashOpeningException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            _logger.LogWarning(ex, "Clash {Clash}: walls not joined: {Reason}; {Details}",
                clash, ex.Message, (ex as ClashOpeningException)?.Details);
            return Skipped(ex is ClashOpeningException ? ex.Message : "Не удалось объединить стены.");
        }

        static ClashAutoFixExecutionResult Skipped(string reason) => new(ClashAutoFixOutcome.Skipped, reason);
    }

    private static ClashWallGroup Classify(ClashWallGroupSettings settings, Wall wall) =>
        settings.ClassifyPrefix(ClashHostKind.Wall,
            ClashWallPrefix.Extract(ClashWallScanHandler.ReadMark(wall)));

    // Null when either wall has no solid-only geometry to compare.
    private static (double Common, double First, double Second)? Measure(Wall first, Wall second)
    {
        using ExtractedElementGeometry a = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(first);
        using ExtractedElementGeometry b = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(second);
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
        return (common, a.Solids.Sum(solid => Math.Abs(solid.Volume)), b.Solids.Sum(solid => Math.Abs(solid.Volume)));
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
