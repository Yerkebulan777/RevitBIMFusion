using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Красные линии на целевом виде в местах пропуска или ошибки: линия — по XY исходного размера.
/// Id линии пишется в лог вместе с причиной, а причина — в Comments линии: от линии можно дойти до строки лога.
/// Прошлые маркеры вида при каждом запуске удаляются.
/// </summary>
internal static class DimensionCopyMarkers
{
    private const string CommentPrefix = "AUTODIM Copy";

    private const int LineWeight = 5;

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
                    Clear(doc, target.View);
                    foreach (ReportReason reason in reasons.Where(static reason => reason.Line is not null))
                    {
                        Mark(doc, target, reason, logger);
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

    private static void Clear(Document doc, View view)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        List<ElementId> stale =
        [
            .. collector.OfClass(typeof(CurveElement))
                .Where(static curve => curve.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString()
                    ?.StartsWith(CommentPrefix, StringComparison.Ordinal) == true)
                .Select(static curve => curve.Id),
        ];
        if (stale.Count > 0)
        {
            _ = doc.Delete(stale);
        }
    }

    private static void Mark(Document doc, DimensionCopyTargetPlan target, ReportReason reason, ILogger logger)
    {
        CopyLinePlan line = reason.Line!.Value;
        try
        {
            using Line geometry = Line.CreateBound(
                new XYZ(line.Start.X, line.Start.Y, target.CutZ),
                new XYZ(line.End.X, line.End.Y, target.CutZ));
            DetailCurve curve = doc.Create.NewDetailCurve(target.View, geometry);
            _ = curve.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
                ?.Set($"{CommentPrefix}: #{reason.SourceId} {reason.Text}");
            using var overrides = new OverrideGraphicSettings();
            _ = overrides.SetProjectionLineColor(new Color(255, 0, 0)).SetProjectionLineWeight(LineWeight);
            target.View.SetElementOverrides(curve.Id, overrides);
            logger.LogInformation(
                "Copy marker {LineId} in {ViewName} ({ViewId}): source dimension #{SourceId} {Kind} {Reason} {Detail}",
                ElementIdHelper.GetRaw(curve.Id),
                target.View.Name,
                target.ViewId,
                reason.SourceId,
                reason.IsError ? "error" : "skip",
                reason.Text,
                reason.Detail);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Copy marker for source dimension #{SourceId} in view {ViewId} not drawn.", reason.SourceId, target.ViewId);
        }
    }
}
