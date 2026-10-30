using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>Строка выбора целевого вида. Только значения: живые Revit-объекты в WPF не попадают.</summary>
public sealed record DimensionCopyTargetRow(long Id, string Name, string LevelName, double Elevation)
{
    public string ViewTypeName { get; init; } = string.Empty;
}

/// <summary>Preflight-план переноса: считается без записи, применяется отдельным вызовом.</summary>
public sealed class DimensionCopyPlan
{
    private readonly IReadOnlyList<ReportLine> _preview;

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
        _preview = BuildPreview();
    }

    /// <summary>Сводка preflight построчно, с тоном для окна результата.</summary>
    public IReadOnlyList<ReportLine> PreviewLines => _preview;

    public ViewPlan Source { get; }

    public string SourceName => Source.Name;

    public int SourceChainCount => SourceChains.Count;

    public int TargetCount => Targets.Count;

    public int CreatableCount => Targets.Sum(static target => target.CreatableCount);

    public int PresentCount => Targets.Sum(static target => target.PresentCount);

    /// <summary>Один скип — решение «цепочка × целевой вид»; пропуски источника не считаются дважды.</summary>
    public int SkippedCount => Targets.Sum(static target => target.SkippedCount);

    /// <summary>Сводка preflight: что будет создано, что уже есть, что пропускается.</summary>
    public string Preview => string.Join(Environment.NewLine, _preview.Select(static line => line.Text));

    internal long SourceViewId { get; }

    internal IReadOnlyList<DimensionCopyTargetPlan> Targets { get; }

    internal IReadOnlyList<CopyChainSource> SourceChains { get; }

    internal DimensionCopyTolerances Tolerances { get; }

    private List<ReportLine> BuildPreview()
    {
        var planned = new Dictionary<string, int>();
        foreach (DimensionCopyTargetPlan target in Targets)
        {
            string level = DimensionCopyReport.LevelName(target);
            planned[level] = (planned.TryGetValue(level, out int count) ? count : 0) + target.CreatableCount;
        }

        return [.. DimensionCopyReport.ByLevel(planned, [.. Targets.SelectMany(DimensionCopyReport.Problems)])];
    }
}

public enum ReportTone
{
    Normal,
    Skipped,
    Error,
}

/// <summary>Строка отчёта: текст и тон (обычный — чёрный, пропуск — оранжевый, ошибка — красный).</summary>
public sealed record ReportLine(string Text, ReportTone Tone = ReportTone.Normal);

internal static class DimensionCopyReport
{
    internal static string LevelName(DimensionCopyTargetPlan target)
        => target.View.IsValidObject ? target.View.GenLevel?.Name ?? target.View.Name : "?";

    /// <summary>Проблемы предпроверки вида: ошибка вида целиком и по пропуску на цепочку.</summary>
    internal static IEnumerable<(string Level, ReportTone Tone, string Text)> Problems(DimensionCopyTargetPlan target)
    {
        string level = LevelName(target);
        if (target.Status == DimensionCopyStatus.Failed && target.Chains.Count == 0)
        {
            yield return (level, ReportTone.Error, "не удалось проверить вид: " + target.Detail);
        }

        foreach (DimensionCopyChainPlan chain in target.Chains.Where(static chain => !chain.Status.IsSuccess()))
        {
            yield return (level, ReportTone.Skipped, chain.Status.ToText());
        }
    }

    /// <summary>По уровню: уникальные причины с числом случаев, ошибки первыми, затем частые.</summary>
    internal static IEnumerable<ReportLine> ByLevel(
        IReadOnlyDictionary<string, int> createdByLevel,
        IReadOnlyCollection<(string Level, ReportTone Tone, string Text)> reasons)
    {
        foreach (KeyValuePair<string, int> level in createdByLevel)
        {
            yield return new($"Уровень: {level.Key}  ({level.Value})");
            foreach (var group in reasons
                         .Where(reason => reason.Level == level.Key)
                         .GroupBy(static reason => (reason.Tone, reason.Text))
                         .OrderByDescending(static group => group.Key.Tone == ReportTone.Error)
                         .ThenByDescending(static group => group.Count()))
            {
                string tag = group.Key.Tone == ReportTone.Error ? "ошибка" : "пропуск";
                yield return new($"      {group.Count()} ({tag}) - {group.Key.Text}", group.Key.Tone);
            }

            yield return new(string.Empty);
        }
    }
}

public sealed record DimensionCopyResult(
    bool IsSuccess,
    string Message,
    int Created,
    int AlreadyPresent,
    int Skipped,
    int Failed,
    IReadOnlyList<ReportLine> Lines);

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
            message = view is null ? "ActiveView: null." : $"ActiveView: {view.ViewType}";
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
            message = "Dependent view: source must be a primary floor plan.";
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
                view.GenLevel!.Name,
                view.GenLevel!.ProjectElevation)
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
        var reasons = new List<(string Level, ReportTone Tone, string Text)>();
        var createdByLevel = new Dictionary<string, int>();
        foreach (DimensionCopyTargetPlan target in plan.Targets)
        {
            string levelName = DimensionCopyReport.LevelName(target);
            if (!createdByLevel.ContainsKey(levelName))
            {
                createdByLevel[levelName] = 0;
            }

            present += target.PresentCount;
            skipped += target.SkippedCount;
            reasons.AddRange(DimensionCopyReport.Problems(target));
            if (target.CreatableCount == 0)
            {
                if (target.Status == DimensionCopyStatus.Failed && target.Chains.Count == 0)
                {
                    failed++;
                }

                continue;
            }

            // Обёртки Document могут различаться по ссылке, поэтому сравнение по пути файла.
            if (!target.View.IsValidObject
                || !string.Equals(target.View.Document.PathName, doc.PathName, StringComparison.OrdinalIgnoreCase))
            {
                failed++;
                _logger.LogWarning("Copy: target view {ViewName} is invalid or in another document.", target.View.IsValidObject ? target.View.Name : "?");
                reasons.Add((DimensionCopyReport.LevelName(target), ReportTone.Error, "вид недоступен или в другом документе"));
                continue;
            }

            (int viewCreated, int viewSkipped, int viewFailed, List<(ReportTone Tone, string Text)> notes) = ApplyView(plan, target);
            created += viewCreated;
            createdByLevel[DimensionCopyReport.LevelName(target)] += viewCreated;
            skipped += viewSkipped;
            failed += viewFailed;
            reasons.AddRange(notes.Select(note => (DimensionCopyReport.LevelName(target), note.Tone, note.Text)));
        }

        int totalSkipped = skipped;

        _logger.LogInformation(
            "Copy done: created {Created}, already {Present}, skipped {Skipped}, failed {Failed}.",
            created,
            present,
            totalSkipped,
            failed);

        bool success = plan.Targets.Count > 0 && (created > 0 || present > 0);
        var report = new List<ReportLine>();
        if (plan.SourceChains.Count == 0)
        {
            report.Add(new("В исходном виде нет линейных размеров."));
        }

        report.AddRange(DimensionCopyReport.ByLevel(createdByLevel, reasons));

        string text = string.Join(Environment.NewLine, report.Select(static line => line.Text));
        return new DimensionCopyResult(success, text, created, present, totalSkipped, failed, report);
    }

    private static (int Created, int Skipped, int Failed, List<(ReportTone Tone, string Text)> Notes) ApplyView(DimensionCopyPlan plan, DimensionCopyTargetPlan target)
    {
        Document doc = target.View.Document;
        int created = 0, skipped = 0;
        var notes = new List<(ReportTone Tone, string Text)>();
        using var transaction = new Transaction(doc, "AUTODIM Copy to Floors: " + target.View.Name);
        if (transaction.Start() != TransactionStatus.Started)
        {
            _logger.LogWarning("Copy view {ViewId}: transaction did not start.", target.ViewId);
            return (0, 0, 1, [(ReportTone.Error, "транзакция не началась")]);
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
                    notes.Add((ReportTone.Skipped, "тип размера недоступен"));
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
                    return (0, 0, 1, [(ReportTone.Error, "сбой, вид откатан: " + outcome.Detail)]);
                }

                skipped++;
                notes.Add((
                    ReportTone.Skipped,
                    outcome.Detail.StartsWith("created segments mismatch", StringComparison.Ordinal)
                        ? "после создания длины сегментов не совпали с исходным"
                        : outcome.Status.ToText()));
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
                return (created, skipped, 0, notes);
            }

            _logger.LogWarning("Copy view {ViewId}: commit failed, view rolled back.", target.ViewId);
            return (0, skipped, Math.Max(created, 1), [.. notes, (ReportTone.Error, "Revit не принял изменения вида, откат")]);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Copy view {ViewId} failed, changes rolled back.", target.ViewId);
            if (!transaction.HasEnded())
            {
                _ = transaction.RollBack();
            }

            return (0, skipped, Math.Max(created, 1), [.. notes, (ReportTone.Error, "сбой, вид откатан: " + ex.Message)]);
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
