using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Pipeline;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Copy;

/// <summary>
/// Строгое создание размера: одна SubTransaction на цепочку, полный состав привязок, обратная проверка
/// фактических ссылок и сегментов, затем перенос раскладки текста источника (<see cref="DimensionCopyText"/>). Fallback с потерей привязки из <see cref="PlanLineDimensioner"/> не используется.
/// </summary>
internal static class DimensionCopyCreator
{
    /// <param name="Threw">Цепочка пропущена из-за неожиданного исключения, а не обычного отказа.</param>
    internal sealed record Outcome(DimensionCopyStatus Status, long DimensionId, string Detail, bool Threw = false);

    /// <summary>
    /// Неожиданное исключение одной цепочки пропускает только её: SubTransaction откатывается при Dispose,
    /// остальные цепочки вида создаются.
    /// </summary>
    internal static Outcome Create(
        ViewPlan view,
        double cutZ,
        DimensionCopyChainPlan plan,
        DimensionType type,
        DimensionCopyTolerances tolerances,
        ILogger logger)
    {
        try
        {
            return CreateWithGridRetry(view, cutZ, plan, type, tolerances, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            logger.LogWarning(ex, "Copy {SourceId}: chain skipped after exception in view {ViewId}.", plan.Source.DimensionId, view.Id);
            return new Outcome(DimensionCopyStatus.Rejected, 0, ex.Message, Threw: true);
        }
    }

    private static Outcome CreateWithGridRetry(
        ViewPlan view,
        double cutZ,
        DimensionCopyChainPlan plan,
        DimensionType type,
        DimensionCopyTolerances tolerances,
        ILogger logger)
    {
        if (plan.Line is not { } line || plan.Picks.Count < 2)
        {
            return new Outcome(DimensionCopyStatus.Rejected, 0, "plan is incomplete");
        }

        List<Reference> references = [.. plan.Picks.Select(static pick => pick.Reference)];
        Outcome outcome = TryCreate(view, cutZ, line, references, plan, type, tolerances, logger);
        if (outcome.Status == DimensionCopyStatus.Created || !plan.Picks.Any(static pick => pick.IsGrid))
        {
            return outcome;
        }

        // Известный отказ первого прогона: Revit может выбросить ссылку на ось из геометрии вида.
        // Повтор — только ссылкой элемента оси и только при полном составе привязок.
        Document doc = view.Document;
        List<Reference> byElement = [];
        foreach (DimensionCopyFaceMatcher.Pick pick in plan.Picks)
        {
            if (pick.IsGrid && doc.GetElement(ElementIdHelper.Create(pick.HostId)) is Grid grid)
            {
                byElement.Add(new Reference(grid));
                continue;
            }

            byElement.Add(pick.Reference);
        }

        Outcome retry = TryCreate(view, cutZ, line, byElement, plan, type, tolerances, logger);
        if (retry.Status != DimensionCopyStatus.Created)
        {
            // Первый отказ теряется за возвратом outcome: сохраняем причину повтора в лог.
            logger.LogInformation(
                "Copy {SourceId}: grid retry failed: {Status} {Detail}.",
                plan.Source.DimensionId,
                retry.Status.ToCode(),
                retry.Detail);
        }

        return retry.Status == DimensionCopyStatus.Created ? retry : outcome;
    }

    private static Outcome TryCreate(
        ViewPlan view,
        double cutZ,
        CopyLinePlan line,
        IReadOnlyList<Reference> references,
        DimensionCopyChainPlan plan,
        DimensionType type,
        DimensionCopyTolerances tolerances,
        ILogger logger)
    {
        line = line with { Start = new XYZ(line.Start.X, line.Start.Y, cutZ) };
        Document doc = view.Document;
        using SubTransaction sub = new(doc);
        if (sub.Start() != TransactionStatus.Started)
        {
            return new Outcome(DimensionCopyStatus.Failed, 0, "subtransaction did not start");
        }

        Dimension? created;
        try
        {
            using Line dimensionLine = Line.CreateBound(line.Start, line.End);
            created = DimensionHelper.CreateDimension(view, dimensionLine, references, type);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Copy {SourceId}: creation failed in view {ViewId}.", plan.Source.DimensionId, view.Id);
            return RollBack(sub, ex.Message);
        }

        if (created is null)
        {
            return RollBack(sub, "Revit did not accept the dimension");
        }

        var inspection = Inspect(view, created, plan, line, tolerances);
        if (inspection.Status != DimensionCopyStatus.Ready)
        {
            return RollBack(sub, inspection.Detail, inspection.Status);
        }

        // Раскладка текста — после проверки привязок: текст не меняет геометрию, а отказ не отменяет размер.
        long dimensionId = ElementIdHelper.GetRaw(created.Id);
        // Диагностика читает Revit API на каждую копию: только при включённом Debug.
        bool detail = logger.IsEnabled(LogLevel.Debug);
        string sourceText = detail ? DimensionCopyTextLog.Capture(doc, plan.Source.DimensionId) : string.Empty;
        string sourceGeometry = detail ? DimensionCopyTextLog.SourceGeometry(plan.Source) : string.Empty;
        string beforeText = detail ? DimensionCopyTextLog.Capture(doc, dimensionId) : string.Empty;
        DimensionCopyText.Result text = DimensionCopyText.Apply(created, plan.Source.Text, line, [.. plan.Picks.Select(static pick => pick.Along)], tolerances);
        // Короткая строка (applied/missed) остаётся на Information: по ней виден сбой раскладки.
        logger.LogInformation(
            "Copy text {SourceId} -> {DimensionId}: text layout applied {Applied}, missed {Missed}. Apply: {Detail}",
            plan.Source.DimensionId,
            dimensionId,
            text.Applied,
            text.Missed,
            text.Detail);
        if (detail)
        {
            logger.LogDebug(
                "Copy text {SourceId} -> {DimensionId}: Source: {Source}. Source geometry: {Geometry}. Before: {Before}. After apply: {After}",
                plan.Source.DimensionId,
                dimensionId,
                sourceText,
                sourceGeometry,
                beforeText,
                DimensionCopyTextLog.Capture(doc, dimensionId));
        }

        ExistingLinearDimensionPolicy.MarkAsAutoDimension(created);
        if (!DimensionCopyProvenance.Write(created, plan.ProvenanceKey))
        {
            return RollBack(sub, "copy provenance not written");
        }

        return sub.Commit() == TransactionStatus.Committed
            ? new Outcome(DimensionCopyStatus.Created, dimensionId, string.Empty)
            : new Outcome(DimensionCopyStatus.Rejected, 0, "subtransaction commit failed");
    }

    /// <summary>Откат цепочки. Неудачный откат — Failed: размер мог остаться, вид откатит координатор.</summary>
    private static Outcome RollBack(SubTransaction sub, string detail, DimensionCopyStatus status = DimensionCopyStatus.Rejected)
    {
        return sub.RollBack() == TransactionStatus.RolledBack
            ? new Outcome(status, 0, detail)
            : new Outcome(DimensionCopyStatus.Failed, 0, detail + "; chain rollback failed");
    }

    /// <summary>Обратная проверка: состав ссылок, целевые хосты, порядок witness, XY линии и фактические сегменты.</summary>
    private static (DimensionCopyStatus Status, string Detail) Inspect(View view, Dimension created, DimensionCopyChainPlan plan, CopyLinePlan line, DimensionCopyTolerances tolerances)
    {
        view.Document.Regenerate();
        if (created.References.Size != plan.Picks.Count)
        {
            return (DimensionCopyStatus.Rejected, "references " + created.References.Size + " != " + plan.Picks.Count);
        }

        // Концы unbound-линии размера недоступны: геометрия читается тем же способом, что и у источника.
        DimensionCopyStatus status = DimensionCopySourceReader.TryReadGeometry(
            view.Document,
            created,
            tolerances,
            out CopyLinePlan createdLine,
            out List<CopyWitness> witnesses,
            out _,
            out string detail);
        if (status != DimensionCopyStatus.Ready)
        {
            return (DimensionCopyStatus.Rejected, "created geometry unreadable: " + detail);
        }

        CopyWitness[] plannedWitnesses = [.. plan.Picks.Select(static pick => new CopyWitness(pick.HostId, pick.IsGrid, pick.Along, pick.Offset))];
        var planned = new DimensionCopyGeometry.ChainGeometry(line, plannedWitnesses);
        var actual = new DimensionCopyGeometry.ChainGeometry(createdLine, witnesses);
        return DimensionCopyGeometry.InspectCreatedChain(planned, actual, () => ReadMeasured(created), tolerances);
    }

    /// <summary>Фактические сегменты размера; для двух привязок Revit возвращает единое Value.</summary>
    private static (IReadOnlyList<double> Segments, double? Whole) ReadMeasured(Dimension dimension)
    {
        var values = new List<double>();
        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (segment.Value is double value && value > 0)
            {
                values.Add(value);
            }
        }

        if (values.Count > 0)
        {
            return (values, null);
        }

        try
        {
            return (values, dimension.Value);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return (values, null);
        }
    }
}
