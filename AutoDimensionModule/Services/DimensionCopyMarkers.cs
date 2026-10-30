using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Красные линии на целевом виде в местах пропуска или ошибки: линия — по XY исходного размера, на отдельном стиле линий,
/// поэтому очистка прошлых маркеров идёт по стилю, а категория в виде включается. Id линии пишется в лог вместе
/// с причиной, причина дублируется в Comments линии: от линии можно дойти до строки лога.
/// </summary>
internal static class DimensionCopyMarkers
{
    /// <summary>Имя стиля линий: ключ очистки прошлых маркеров, менять нельзя — старые линии перестанут удаляться.</summary>
    private const string StyleName = "AUTODIM_Copy_Skip";

    /// <summary>Заметная, но не жирная линия: тонкая (1) теряется среди размеров.</summary>
    private const int LineWeight = 5;

    private static readonly Color _markerColor = new(255, 0, 0);

    internal static void Draw(
        Document doc,
        IEnumerable<(DimensionCopyTargetPlan Target, IReadOnlyList<ReportReason> Reasons)> groups,
        ILogger logger)
    {
        using var transaction = new Transaction(doc, "AUTODIM Copy: markers");
        if (transaction.Start() != TransactionStatus.Started)
        {
            logger.LogWarning("Copy markers: transaction did not start.");
            return;
        }

        try
        {
            foreach ((DimensionCopyTargetPlan target, IReadOnlyList<ReportReason> reasons) in groups)
            {
                if (target.View.IsValidObject)
                {
                    DebugLineHelper.RemovePreviousDebugLines(doc, target.View, logger, [StyleName]);
                    DebugLineHelper.PlanDebugLineAppearance appearance =
                        DebugLineHelper.CreateAppearance(target.View, StyleName, _markerColor, LineWeight);
                    foreach (ReportReason reason in reasons.Where(static reason => reason.Line is not null))
                    {
                        Mark(doc, target, reason, appearance, logger);
                    }
                }
            }

            _ = transaction.Commit();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Copy markers failed, rolled back.");
            if (!transaction.HasEnded())
            {
                _ = transaction.RollBack();
            }
        }
    }

    private static void Mark(
        Document doc,
        DimensionCopyTargetPlan target,
        ReportReason reason,
        DebugLineHelper.PlanDebugLineAppearance appearance,
        ILogger logger)
    {
        CopyLinePlan line = reason.Line!.Value;
        using Line geometry = Line.CreateBound(
            new XYZ(line.Start.X, line.Start.Y, target.CutZ),
            new XYZ(line.End.X, line.End.Y, target.CutZ));

        // Хелпер сам проецирует линию на плоскость вида и логирует сбой рисования.
        if (DebugLineHelper.TryDraw(doc, target.View, geometry, appearance) is not { } id)
        {
            logger.LogWarning("Copy marker for source dimension #{SourceId} in view {ViewId} not drawn.", reason.SourceId, target.ViewId);
            return;
        }

        // Комментарий — удобство: очистка идёт по стилю, поэтому отсутствие параметра маркер не ломает.
        _ = doc.GetElement(id)?.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set($"AUTODIM Copy: #{reason.SourceId} {reason.Text}");
        logger.LogInformation(
            "Copy marker {LineId} in {ViewName} ({ViewId}): source dimension #{SourceId} {Kind} {Reason} {Detail}",
            ElementIdHelper.GetRaw(id),
            target.View.Name,
            target.ViewId,
            reason.SourceId,
            reason.IsError ? "error" : "skip",
            reason.Text,
            reason.Detail);
    }
}
