using System.Text;
using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>Строка выбора целевого вида. Только значения: живые Revit-объекты в WPF не попадают.</summary>
public sealed record DimensionCopyTargetRow(long Id, string Name, string LevelName)
{
    public string ViewTypeName { get; init; } = string.Empty;
}

/// <summary>Preflight-план переноса: считается без записи, применяется отдельным вызовом.</summary>
public sealed class DimensionCopyPlan
{
    internal DimensionCopyPlan(
        ViewPlan source,
        long sourceViewId,
        IReadOnlyList<DimensionCopyTargetPlan> targets,
        IReadOnlyList<CopyChainSource> sourceChains,
        DimensionCopyTolerances tolerances)
    {
        Source = source;
        SourceViewId = sourceViewId;
        Targets = targets;
        SourceChains = sourceChains;
        Tolerances = tolerances;
    }

    public ViewPlan Source { get; }

    public int TargetCount => Targets.Count;

    public int CreatableCount => Targets.Sum(static target => target.CreatableCount);

    public int PresentCount => Targets.Sum(static target => target.PresentCount);

    /// <summary>Один скип — решение «цепочка × целевой вид»; пропуски источника не считаются дважды.</summary>
    public int SkippedCount => Targets.Sum(static target => target.SkippedCount);

    internal long SourceViewId { get; }

    internal IReadOnlyList<DimensionCopyTargetPlan> Targets { get; }

    internal IReadOnlyList<CopyChainSource> SourceChains { get; }

    internal DimensionCopyTolerances Tolerances { get; }
}

public sealed record DimensionCopyResult(
    int Created,
    int AlreadyPresent,
    int Skipped,
    int Failed,
    IReadOnlyList<string> Lines);

/// <summary>
/// Команда AUTODIM → Copy to Floors: снимок источника, preflight по каждому целевому виду и строгое
/// создание новых размеров. Конвейер AUTODIM → Run не вызывается и не меняется.
/// </summary>
public static class DimensionCopyCoordinator
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(DimensionCopyCoordinator));

    public static bool TryGetSource(View? view, out ViewPlan source, out string message)
    {
        source = null!;
        if (view is not ViewPlan plan)
        {
            message = "Откройте план этажа с размерами для копирования.";
            return false;
        }

        string? validation = DimensionBatch.GetViewValidationError(plan);
        if (validation is not null)
        {
            message = validation;
            return false;
        }

        if (plan.GetPrimaryViewId() != ElementId.InvalidElementId)
        {
            message = "Откройте основной план этажа. Копирование с зависимого вида недоступно.";
            return false;
        }

        source = plan;
        message = string.Empty;
        return true;
    }

    /// <summary>Целевые основные планы других уровней: без шаблонов, зависимых видов и исходного уровня.</summary>
    public static List<DimensionCopyTargetRow> CollectTargets(ViewPlan source)
    {
        using var collector = new FilteredElementCollector(source.Document);
        return [.. collector
            .OfClass(typeof(ViewPlan))
            .Cast<ViewPlan>()
            .Where(view => IsTarget(source, view))
            .OrderBy(static view => view.GenLevel!.ProjectElevation)
            .ThenBy(static view => view.GenLevel!.Name, StringComparer.CurrentCulture)
            .ThenBy(static view => view.Name, StringComparer.CurrentCulture)
            .Select(static view => new DimensionCopyTargetRow(
                ElementIdHelper.GetRaw(view.Id),
                view.Name,
                view.GenLevel!.Name)
            {
                ViewTypeName = view.Document.GetElement(view.GetTypeId())?.Name ?? "",
            })];
    }

    public static DimensionCopyPlan BuildPlan(ViewPlan source, IReadOnlyCollection<long> targetViewIds)
    {
        DimensionCopyTolerances tolerances = DimensionCopyTolerances.Default;
        long sourceViewId = ElementIdHelper.GetRaw(source.Id);
        List<CopyChainSource> chains = DimensionCopySourceReader.Read(source, tolerances);
        var targets = new List<DimensionCopyTargetPlan>();
        foreach (long rawId in targetViewIds)
        {
            if (source.Document.GetElement(ElementIdHelper.Create(rawId)) is not ViewPlan view
                || !view.IsValidObject
                || !IsTarget(source, view))
            {
                continue;
            }

            targets.Add(DimensionCopyPreflight.Build(view, sourceViewId, chains, tolerances, _logger));
        }

        _logger.LogInformation(
            "Copy preflight: source {SourceId} ({ChainCount} chains), targets {TargetCount}.",
            sourceViewId,
            chains.Count,
            targets.Count);
        return new DimensionCopyPlan(source, sourceViewId, targets, chains, tolerances);
    }

    /// <summary>
    /// Создание по плану: одна транзакция на целевой вид, SubTransaction на цепочку.
    /// Неожиданный сбой откатывает только проблемный вид; остальные виды не затрагиваются.
    /// </summary>
    public static DimensionCopyResult Apply(DimensionCopyPlan plan)
    {
        Document doc = plan.Source.Document;
        int created = 0, present = 0, skipped = 0, failed = 0;
        var reasons = new List<ReportReason>();
        var createdByLevel = new Dictionary<string, int>();
        var markers = new List<(DimensionCopyTargetPlan Target, IReadOnlyList<ReportReason> Reasons)>();
        foreach (DimensionCopyTargetPlan target in plan.Targets)
        {
            string level = target.LevelName;
            DimensionCopyReport.AddCreated(createdByLevel, level, 0);
            present += target.PresentCount;
            skipped += target.SkippedCount;
            var own = new List<ReportReason>(target.Problems());
            (int viewCreated, int viewSkipped, int viewFailed) = ApplyTarget(plan, target, doc, own);
            created += viewCreated;
            DimensionCopyReport.AddCreated(createdByLevel, level, viewCreated);
            skipped += viewSkipped;
            failed += viewFailed;
            reasons.AddRange(own);
            markers.Add((target, own));
        }

        DimensionCopyMarkers.Draw(doc, markers, _logger);
        _logger.LogInformation(
            "Copy done: created {Created}, already {Present}, skipped {Skipped}, failed {Failed}.",
            created,
            present,
            skipped,
            failed);

        var report = new List<string>();
        if (plan.SourceChains.Count == 0)
        {
            report.Add("В исходном виде нет линейных размеров.");
        }

        report.AddRange(DimensionCopyReport.ByLevel(createdByLevel, reasons));
        return new DimensionCopyResult(created, present, skipped, failed, report);
    }

    /// <summary>Один целевой вид: создание цепочек плана. Причины пропусков и ошибок дописываются в <paramref name="reasons"/>.</summary>
    private static (int Created, int Skipped, int Failed) ApplyTarget(
        DimensionCopyPlan plan,
        DimensionCopyTargetPlan target,
        Document doc,
        List<ReportReason> reasons)
    {
        if (target.CreatableCount == 0)
        {
            return (0, 0, target.PreflightFailed ? 1 : 0);
        }

        // Обёртки Document могут различаться по ссылке, поэтому сравнение по пути файла.
        if (!target.View.IsValidObject
            || !string.Equals(target.View.Document.PathName, doc.PathName, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Copy: target view {ViewName} is invalid or in another document.", target.View.IsValidObject ? target.View.Name : "?");
            reasons.Add(new(target.LevelName, true, "вид недоступен или в другом документе"));
            return (0, 0, 1);
        }

        (int created, int skipped, int failed, List<ReportReason> notes) = ApplyView(plan, target, target.LevelName);
        reasons.AddRange(notes);
        return (created, skipped, failed);
    }

    private static (int Created, int Skipped, int Failed, List<ReportReason> Notes) ApplyView(
        DimensionCopyPlan plan,
        DimensionCopyTargetPlan target,
        string level)
    {
        Document doc = target.View.Document;
        int created = 0, skipped = 0;
        var notes = new List<ReportReason>();
        var copied = new List<(long SourceId, long DimensionId)>();
        using var transaction = new Transaction(doc, "AUTODIM Copy to Floors: " + target.View.Name);
        if (transaction.Start() != TransactionStatus.Started)
        {
            _logger.LogWarning("Copy view {ViewId}: transaction did not start.", target.ViewId);
            return (0, 0, 1, [new(level, true, "транзакция не началась")]);
        }

        try
        {
            foreach (DimensionCopyChainPlan chain in target.Chains)
            {
                if (chain.Status != DimensionCopyStatus.Ready)
                {
                    continue;
                }

                if (doc.GetElement(ElementIdHelper.Create(chain.Source.DimensionTypeId)) is not DimensionType type)
                {
                    skipped++;
                    notes.Add(new(level, false, "тип размера недоступен", chain.Source.Line, chain.Source.DimensionId, "dimension type " + chain.Source.DimensionTypeId));
                    _logger.LogWarning(
                        "Copy {SourceId} -> {ViewName} ({ViewId}): dimension type {TypeId} unavailable.",
                        chain.Source.DimensionId,
                        target.View.Name,
                        target.ViewId,
                        chain.Source.DimensionTypeId);
                    continue;
                }

                DimensionCopyCreator.Outcome outcome = DimensionCopyCreator.Create(
                    target.View,
                    target.CutZ,
                    chain,
                    type,
                    plan.Tolerances,
                    _logger);
                if (outcome.Status == DimensionCopyStatus.Created)
                {
                    created++;
                    copied.Add((chain.Source.DimensionId, outcome.DimensionId));
                    if (chain.Source.Witnesses.Any(static witness => witness.Substituted))
                    {
                        // Значение копии может отличаться от источника: грань подменена ближайшей стеной.
                        _logger.LogWarning(
                            "Copy {SourceId} -> {ViewName} ({ViewId}): created from approximated source geometry (axis, chord, slanted face or substituted wall; hosts {Hosts}); value may differ from source.",
                            chain.Source.DimensionId,
                            target.View.Name,
                            target.ViewId,
                            string.Join(",", chain.Source.Witnesses.Where(static witness => witness.Substituted).Select(static witness => witness.HostId)));
                    }

                    _logger.LogInformation(
                        "Copy {SourceId} -> {ViewName} ({ViewId}): created dimension {DimensionId}.",
                        chain.Source.DimensionId,
                        target.View.Name,
                        target.ViewId,
                        outcome.DimensionId);
                    continue;
                }

                if (outcome.Status == DimensionCopyStatus.Failed)
                {
                    // Непредвиденный сбой (включая неудавшийся откат цепочки): вид целиком откатывается.
                    _logger.LogError(
                        "Copy {SourceId} -> {ViewName} ({ViewId}): failed {Detail}; view rolled back.",
                        chain.Source.DimensionId,
                        target.View.Name,
                        target.ViewId,
                        outcome.Detail);
                    _ = transaction.RollBack();
                    return (0, 0, 1, [new(level, true, "сбой, вид откатан: " + outcome.Detail, chain.Source.Line, chain.Source.DimensionId, outcome.Detail)]);
                }

                skipped++;
                notes.Add(new(
                    level,
                    outcome.Threw,
                    outcome.Threw ? "сбой при создании цепочки, пропущена" : outcome.Status.ToText(),
                    chain.Source.Line,
                    chain.Source.DimensionId,
                    outcome.Detail));
                _logger.LogWarning(
                    "Copy {SourceId} -> {ViewName} ({ViewId}): {Status} {Detail}.",
                    chain.Source.DimensionId,
                    target.View.Name,
                    target.ViewId,
                    outcome.Status.ToCode(),
                    outcome.Detail);
            }

            if (transaction.Commit() == TransactionStatus.Committed)
            {
                // Commit уже пересчитал Revit: фиксируем фактический текст, не вызывая дополнительную регенерацию.
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    var text = new StringBuilder();
                    foreach (var copy in copied)
                    {
                        text.AppendLine().Append("Copy text ").Append(copy.SourceId).Append(" -> ").Append(copy.DimensionId)
                            .Append(": after view commit: ").Append(DimensionCopyTextLog.Capture(doc, copy.DimensionId));
                    }

                    _logger.LogDebug("Copy text view {ViewId}: final positions {Positions}", target.ViewId, text.ToString());
                }

                return (created, skipped, 0, notes);
            }

            _logger.LogWarning("Copy view {ViewId}: commit failed, view rolled back.", target.ViewId);
            return (0, skipped, Math.Max(created, 1), [.. notes, new(level, true, "Revit не принял изменения вида, откат")]);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Copy view {ViewId} failed, changes rolled back.", target.ViewId);
            if (!transaction.HasEnded())
            {
                _ = transaction.RollBack();
            }

            return (0, skipped, Math.Max(created, 1), [.. notes, new(level, true, "сбой, вид откатан: " + ex.Message)]);
        }
    }

    private static bool IsTarget(ViewPlan source, ViewPlan view)
    {
        if (view.Id == source.Id
            || view.IsTemplate
            || view.GenLevel is null
            || source.GenLevel is null
            || view.GenLevel.Id == source.GenLevel.Id
            || DimensionBatch.GetViewValidationError(view) is not null)
        {
            return false;
        }

        return view.GetPrimaryViewId() == ElementId.InvalidElementId;
    }
}
