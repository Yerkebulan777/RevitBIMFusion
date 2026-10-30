using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Строгое создание размера: одна SubTransaction на цепочку, полный состав привязок, обратная проверка
/// фактических ссылок и сегментов, затем перенос раскладки текста источника (<see cref="DimensionCopyText"/>). Fallback с потерей привязки из <see cref="PlanLineDimensioner"/> не используется.
/// </summary>
internal static class DimensionCopyCreator
{
    /// <summary>Начало причины отказа по длинам сегментов: по нему отказ получает статус SegmentMismatch.</summary>
    private const string SegmentMismatchPrefix = "created segments mismatch";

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
        Document doc = view.Document;
        using SubTransaction sub = new(doc);
        if (sub.Start() != TransactionStatus.Started)
        {
            return new Outcome(DimensionCopyStatus.Failed, 0, "subtransaction did not start");
        }

        Dimension? created;
        try
        {
            using Line dimensionLine = Line.CreateBound(
                new XYZ(line.Start.X, line.Start.Y, cutZ),
                new XYZ(line.End.X, line.End.Y, cutZ));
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

        string invalid = Inspect(view, created, plan, line, tolerances);
        if (invalid.Length > 0)
        {
            return RollBack(
                sub,
                invalid,
                invalid.StartsWith(SegmentMismatchPrefix, StringComparison.Ordinal) ? DimensionCopyStatus.SegmentMismatch : DimensionCopyStatus.Rejected);
        }

        // Раскладка текста — после проверки привязок: текст не меняет геометрию, а отказ не отменяет размер.
        DimensionCopyText.Result text = DimensionCopyText.Apply(created, plan.Source.Text, tolerances);
        if (text.Missed > 0)
        {
            logger.LogInformation(
                "Copy {SourceId}: text layout applied {Applied}, missed {Missed}: {Detail}.",
                plan.Source.DimensionId,
                text.Applied,
                text.Missed,
                text.Detail);
        }

        ExistingLinearDimensionPolicy.MarkAsAutoDimension(created);
        if (!DimensionCopyProvenance.Write(created, plan.ProvenanceKey))
        {
            return RollBack(sub, "copy provenance not written");
        }

        long dimensionId = ElementIdHelper.GetRaw(created.Id);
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
    private static string Inspect(View view, Dimension created, DimensionCopyChainPlan plan, CopyLinePlan line, DimensionCopyTolerances tolerances)
    {
        view.Document.Regenerate();
        if (created.References.Size != plan.Picks.Count)
        {
            return "references " + created.References.Size + " != " + plan.Picks.Count;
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
            return "created geometry unreadable: " + detail;
        }

        bool direct = PlanarMath.DistanceXy(createdLine.Start, line.Start) <= tolerances.PositionFt
            && PlanarMath.DistanceXy(createdLine.End, line.End) <= tolerances.PositionFt;
        bool reversed = PlanarMath.DistanceXy(createdLine.Start, line.End) <= tolerances.PositionFt
            && PlanarMath.DistanceXy(createdLine.End, line.Start) <= tolerances.PositionFt;
        if (!direct && !reversed)
        {
            double startDelta = Math.Min(
                PlanarMath.DistanceXy(createdLine.Start, line.Start),
                PlanarMath.DistanceXy(createdLine.Start, line.End));
            double endDelta = Math.Min(
                PlanarMath.DistanceXy(createdLine.End, line.Start),
                PlanarMath.DistanceXy(createdLine.End, line.End));
            return "created line off the source XY line by "
                + UnitManager.FootToMm(startDelta) + "/" + UnitManager.FootToMm(endDelta) + " mm (start/end)";
        }

        // Порядок References после NewDimension Revit не гарантирует: Signature упорядочивает witness
        // вдоль линии, поэтому сравнение не зависит от индексов входного массива.
        CopyChainSignature expected = DimensionCopyGeometry.Signature(
            line,
            [.. plan.Picks.Select(static pick => new CopyWitness(pick.HostId, pick.IsGrid, pick.Along, pick.Offset))]);
        CopyChainSignature actual = DimensionCopyGeometry.Signature(line, witnesses);
        if (!expected.HostIds.SequenceEqual(actual.HostIds))
        {
            return "created hosts " + string.Join("/", actual.HostIds) + " != planned " + string.Join("/", expected.HostIds);
        }

        status = DimensionCopyGeometry.ValidateChain(expected.Alongs, actual.Alongs, tolerances, out detail);
        if (status != DimensionCopyStatus.Ready)
        {
            return "created witness mismatch: " + detail;
        }

        ReadMeasured(created, out IReadOnlyList<double> reported, out double? whole);
        IReadOnlyList<double> intervals = DimensionCopyGeometry.Intervals(actual.Alongs);
        status = DimensionCopyGeometry.ValidateMeasurements(intervals, reported, whole, tolerances, out detail);
        if (status != DimensionCopyStatus.Ready)
        {
            // Revit отдаёт сегменты в направлении, которое может быть обратным направлению witness (на практике
            // отказы были точным разворотом). Хосты и позиции уже проверены выше, поэтому допустим любой из двух порядков.
            status = DimensionCopyGeometry.ValidateMeasurements([.. intervals.Reverse()], reported, whole, tolerances, out _);
        }

        return status == DimensionCopyStatus.Ready
            ? string.Empty
            : $"{SegmentMismatchPrefix}: {detail}; between references mm [{Mm(intervals)}]; Revit segments mm [{Mm(reported)}]; "
                + $"source order along mm [{Mm(plan.Picks.Select(static pick => pick.Along))}]";
    }

    /// <summary>Фактические сегменты размера; для двух привязок Revit возвращает единое Value.</summary>
    private static void ReadMeasured(Dimension dimension, out IReadOnlyList<double> segments, out double? whole)
    {
        var values = new List<double>();
        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (segment.Value is double value && value > 0)
            {
                values.Add(value);
            }
        }

        segments = values;
        whole = null;
        if (values.Count > 0)
        {
            return;
        }

        try
        {
            whole = dimension.Value;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            whole = null;
        }
    }

    private static string Mm(IEnumerable<double> feet) => string.Join(" / ", feet.Select(DimensionCopyFaceMatcher.FormatMm));
}
