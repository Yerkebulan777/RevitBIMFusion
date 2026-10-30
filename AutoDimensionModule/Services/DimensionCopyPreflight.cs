using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed record CopyExistingChain(long DimensionId, string? SourceKey, CopyChainSignature? Signature, CopySpan? Span);

internal sealed record DimensionCopyChainPlan(
    CopyChainSource Source,
    string ProvenanceKey,
    DimensionCopyStatus Status,
    string Detail,
    CopyLinePlan? Line,
    IReadOnlyList<DimensionCopyFaceMatcher.Pick> Picks)
{
    internal static DimensionCopyChainPlan Skip(CopyChainSource source, string provenanceKey, DimensionCopyStatus status, string detail)
        => new(source, provenanceKey, status, detail, null, []);
}

internal sealed record DimensionCopyTargetPlan(
    ViewPlan View,
    double CutZ,
    IReadOnlyList<DimensionCopyChainPlan> Chains,
    DimensionCopyStatus Status,
    string Detail)
{
    private string? _levelName;

    internal long ViewId => ElementIdHelper.GetRaw(View.Id);

    /// <summary>Уровень вида для отчёта; недоступный вид — «?». Читается один раз.</summary>
    internal string LevelName => _levelName ??= View.IsValidObject ? View.GenLevel?.Name ?? View.Name : "?";

    /// <summary>Предпроверка вида не состоялась целиком (нет цепочек и статус Failed).</summary>
    internal bool PreflightFailed => Status == DimensionCopyStatus.Failed && Chains.Count == 0;

    /// <summary>Проблемы предпроверки: ошибка вида целиком и по пропуску на цепочку (с линией источника для маркера).</summary>
    internal IEnumerable<ReportReason> Problems()
    {
        string level = LevelName;
        if (PreflightFailed)
        {
            yield return new(level, true, "не удалось проверить вид: " + Detail);
        }

        foreach (DimensionCopyChainPlan chain in Chains.Where(static chain => !chain.Status.IsSuccess()))
        {
            yield return new(level, false, chain.Status.ToText(), chain.Source.Line, chain.Source.DimensionId, chain.Detail);
        }
    }

    internal int CreatableCount => Chains.Count(static chain => chain.Status == DimensionCopyStatus.Ready);

    internal int PresentCount => Chains.Count(static chain => chain.Status == DimensionCopyStatus.AlreadyPresent);

    internal int SkippedCount => Chains.Count(static chain => chain.Status is not (DimensionCopyStatus.Ready or DimensionCopyStatus.AlreadyPresent));

    internal static DimensionCopyTargetPlan Failed(ViewPlan view, double cutZ, string detail)
        => new(view, cutZ, [], DimensionCopyStatus.Failed, detail);
}

/// <summary>
/// Preflight без записи: сопоставление хостов, подбор граней, контроль witness/сегментов и поиск дублей.
/// Результат — план, который либо передаётся в создание, либо показывает причины пропуска.
/// </summary>
internal static class DimensionCopyPreflight
{
    internal static DimensionCopyTargetPlan Build(
        ViewPlan target,
        long sourceViewId,
        IReadOnlyList<CopyChainSource> sourceChains,
        DimensionCopyTolerances tolerances,
        ILogger logger)
    {
        double cutZ;
        try
        {
            cutZ = LevelHelper.GetCutPlaneElevation(target);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Copy preflight view {ViewId}: cut plane unavailable.", ElementIdHelper.GetRaw(target.Id));
            return DimensionCopyTargetPlan.Failed(target, 0, "cut plane unavailable: " + ex.Message);
        }

        try
        {
            using DimensionCopyTargetIndex index = DimensionCopyTargetIndex.Create(target, cutZ);
            List<CopyExistingChain> existing = ReadExisting(target, tolerances, logger);
            List<DimensionCopyChainPlan> plans = [];

            foreach (CopyChainSource chain in sourceChains)
            {
                // Сбой одной цепочки пропускает только её.
                try
                {
                    plans.Add(Match(target, index, chain, existing, sourceViewId, tolerances, logger));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    logger.LogWarning(ex, "Copy preflight view {ViewId}: chain {SourceId} failed.", ElementIdHelper.GetRaw(target.Id), chain.DimensionId);
                    plans.Add(DimensionCopyChainPlan.Skip(
                        chain,
                        DimensionCopyProvenance.Encode(sourceViewId, chain.UniqueId),
                        DimensionCopyStatus.Rejected,
                        "preflight failed: " + ex.Message));
                }
            }

            DimensionCopyTargetPlan plan = new(target, cutZ, plans, Summarize(plans), string.Empty);
            LogReasons(plan, tolerances, logger);
            return plan;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Copy preflight failed for view {ViewId}.", ElementIdHelper.GetRaw(target.Id));
            return DimensionCopyTargetPlan.Failed(target, cutZ, "preflight failed: " + ex.Message);
        }
    }

    /// <summary>По строке на каждую несоздаваемую цепочку плюс итог вида: разбор идёт по логу.</summary>
    private static void LogReasons(DimensionCopyTargetPlan plan, DimensionCopyTolerances tolerances, ILogger logger)
    {
        foreach (DimensionCopyChainPlan chain in plan.Chains)
        {
            if (!chain.Status.IsSuccess())
            {
                logger.LogInformation(
                    "Copy preflight view {ViewId} ({ViewName}): #{SourceId} {Status} {Detail}",
                    plan.ViewId,
                    plan.View.Name,
                    chain.Source.DimensionId,
                    chain.Status.ToCode(),
                    chain.Detail);
            }
        }

        string reasons = string.Join(
            ", ",
            plan.Chains.Where(static chain => !chain.Status.IsSuccess())
                .GroupBy(static chain => chain.Status.ToCode())
                .OrderByDescending(static group => group.Count())
                .Select(static group => group.Key + " " + group.Count()));
        logger.LogInformation(
            "Copy preflight view {ViewId} ({ViewName}): cut {CutMm} mm, tolerance {TolMm} mm, create {Create}, existing {Existing}, skip {Skip}{Reasons}.",
            plan.ViewId,
            plan.View.Name,
            UnitManager.FootToMm(plan.CutZ),
            UnitManager.FootToMm(tolerances.PositionFt, 2),
            plan.CreatableCount,
            plan.PresentCount,
            plan.SkippedCount,
            reasons.Length > 0 ? " (" + reasons + ")" : string.Empty);
    }

    private static DimensionCopyStatus Summarize(IReadOnlyList<DimensionCopyChainPlan> plans)
    {
        if (plans.Any(static plan => plan.Status == DimensionCopyStatus.Ready))
        {
            return DimensionCopyStatus.Ready;
        }

        if (plans.Count == 0)
        {
            return DimensionCopyStatus.Unsupported;
        }

        if (plans.All(static plan => plan.Status.IsSuccess()))
        {
            return DimensionCopyStatus.AlreadyPresent;
        }

        return plans[0].Status;
    }

    private static DimensionCopyChainPlan Match(
        ViewPlan target,
        DimensionCopyTargetIndex index,
        CopyChainSource chain,
        IReadOnlyList<CopyExistingChain> existing,
        long sourceViewId,
        DimensionCopyTolerances tolerances,
        ILogger logger)
    {
        string provenanceKey = DimensionCopyProvenance.Encode(sourceViewId, chain.UniqueId);
        if (chain.Status != DimensionCopyStatus.Ready || chain.Line is not { } line || chain.Hosts.Count == 0)
        {
            return DimensionCopyChainPlan.Skip(
                chain,
                provenanceKey,
                chain.Status,
                chain.Detail.Length > 0 ? chain.Detail : "source chain is not readable");
        }

        // Стены не сопоставляются как элементы: грань ищется сразу по плоскости (DimensionCopyFaceMatcher).
        // Оси — общий датум уровней: сопоставление по линии, концы не сравниваются.
        List<CopyHostAxis> gridHosts = [.. chain.Hosts.Where(static host => host.IsGrid)];
        var grids = new Dictionary<long, CopyHostAxis>();
        if (gridHosts.Count > 0)
        {
            IReadOnlyList<CopyHostAxis> nearby = index.Nearby(gridHosts, tolerances.PositionFt);
            XYZ[] anchors = [.. gridHosts.Select(static host => host.Start)];
            DimensionCopyGeometry.HostMatch hostMatch = DimensionCopyGeometry.MatchHosts(gridHosts, anchors, nearby, tolerances);
            if (hostMatch.Status != DimensionCopyStatus.Ready)
            {
                return DimensionCopyChainPlan.Skip(chain, provenanceKey, hostMatch.Status, hostMatch.Detail);
            }

            for (int position = 0; position < gridHosts.Count; position++)
            {
                grids[gridHosts[position].HostId] = nearby[hostMatch.TargetBySource[position]];
            }
        }

        DimensionCopyFaceMatcher.Outcome faces = DimensionCopyFaceMatcher.Match(index, line, chain.Witnesses, grids, tolerances);
        if (faces.Status != DimensionCopyStatus.Ready)
        {
            return DimensionCopyChainPlan.Skip(chain, provenanceKey, faces.Status, faces.Detail);
        }

        IReadOnlyList<double> sourceAlongs = DimensionCopyGeometry.Along(chain.Witnesses);
        IReadOnlyList<double> targetAlongs = [.. faces.Picks.Select(static pick => pick.Along)];
        DimensionCopyStatus status = DimensionCopyGeometry.ValidateChain(sourceAlongs, targetAlongs, tolerances, out string detail);
        if (status != DimensionCopyStatus.Ready)
        {
            return DimensionCopyChainPlan.Skip(chain, provenanceKey, status, detail);
        }

        // Грань цели могла сместиться в пределах допуска: дрейф пишется в лог, размер на цели измерит другое значение.
        double drift = 0;
        for (int position = 0; position < Math.Min(sourceAlongs.Count, targetAlongs.Count); position++)
        {
            drift = Math.Max(drift, Math.Abs(targetAlongs[position] - sourceAlongs[position]));
        }

        if (drift > UnitManager.MmToFoot(1))
        {
            logger.LogInformation(
                "Copy preflight view {ViewId} ({ViewName}): #{SourceId} target faces drift up to {Drift} mm from source.",
                ElementIdHelper.GetRaw(target.Id),
                target.Name,
                chain.DimensionId,
                UnitManager.FootToWholeMm(drift));
        }

        CopyChainSignature planned = DimensionCopyGeometry.Signature(
            line,
            [.. faces.Picks.Select(static pick => new CopyWitness(pick.HostId, pick.IsGrid, pick.Along, pick.Offset))]);
        DimensionCopyStatus? duplicate = FindDuplicate(
            planned,
            provenanceKey,
            new CopySpan(line, targetAlongs.Min(), targetAlongs.Max()),
            existing,
            tolerances,
            out long duplicateId);
        if (duplicate is DimensionCopyStatus duplicateStatus)
        {
            logger.LogInformation(
                "Copy {SourceId} -> {ViewName} ({ViewId}): {Status} (dimension {DimensionId}).",
                chain.DimensionId,
                target.Name,
                ElementIdHelper.GetRaw(target.Id),
                duplicateStatus.ToCode(),
                duplicateId);
            return DimensionCopyChainPlan.Skip(
                chain,
                provenanceKey,
                duplicateStatus,
                (duplicateStatus == DimensionCopyStatus.NearbyExisting ? "within " + DimensionCopyFaceMatcher.FormatMm(tolerances.NearbyFt) + " mm: " : string.Empty)
                    + "existing dimension " + duplicateId);
        }

        return new DimensionCopyChainPlan(chain, provenanceKey, DimensionCopyStatus.Ready, string.Empty, line, faces.Picks);
    }

    /// <summary>
    /// Своя копия того же источника — по подписи (уже есть / устарела), независимо от расстояния.
    /// Любой параллельный размер на той же линии (поперёк ±PositionFt, концы вдоль ±NearbyFt) — тоже «уже есть».
    /// Чужой параллельный размер рядом с планируемой линией — пропуск. Приоритет: уже есть, устарела, рядом.
    /// </summary>
    private static DimensionCopyStatus? FindDuplicate(
        CopyChainSignature planned,
        string plannedSource,
        CopySpan plannedSpan,
        IReadOnlyList<CopyExistingChain> existing,
        DimensionCopyTolerances tolerances,
        out long dimensionId)
    {
        dimensionId = 0;
        DimensionCopyStatus? found = null;
        foreach (CopyExistingChain candidate in existing)
        {
            DimensionCopyStatus? status = DimensionCopyDuplicateDetector.Classify(planned, candidate.Signature, candidate.SourceKey, plannedSource, tolerances);
            // Та же линия — «уже есть» независимо от метки и порядка кандидатов (в том числе поверх «устарела» у соседа).
            if (status != DimensionCopyStatus.AlreadyPresent && candidate.Span is { } span)
            {
                if (DimensionCopyGeometry.IsSameLine(plannedSpan, span, tolerances))
                {
                    status = DimensionCopyStatus.AlreadyPresent;
                }
                else if (status is null && DimensionCopyGeometry.IsNearbyParallel(plannedSpan, span, tolerances))
                {
                    status = DimensionCopyStatus.NearbyExisting;
                }
            }

            if (status is { } current && (found is null || Priority(current) > Priority(found.Value)))
            {
                found = current;
                dimensionId = candidate.DimensionId;
            }

            if (found == DimensionCopyStatus.AlreadyPresent)
            {
                break;
            }
        }

        return found;
    }

    private static int Priority(DimensionCopyStatus status) => status switch
    {
        DimensionCopyStatus.AlreadyPresent => 3,
        DimensionCopyStatus.OutdatedCopy => 2,
        _ => 1,
    };

    private static List<CopyExistingChain> ReadExisting(View target, DimensionCopyTolerances tolerances, ILogger logger)
    {
        List<CopyExistingChain> result = [];
        foreach (Dimension dimension in ExistingLinearDimensionPolicy.CollectOwnedLinearDimensions(target))
        {
            string? source = DimensionCopyProvenance.Read(dimension);
            CopyChainSignature? signature = null;
            CopySpan? span = null;
            try
            {
                // Unbound-линия размера нормализуется так же, как у источника: иначе подпись не сравнится.
                if (DimensionCopySourceReader.TryReadGeometry(
                        target.Document,
                        dimension,
                        tolerances,
                        out CopyLinePlan line,
                        out List<CopyWitness> witnesses,
                        out _,
                        out _) == DimensionCopyStatus.Ready)
                {
                    signature = DimensionCopyGeometry.Signature(line, witnesses);
                    IReadOnlyList<double> alongs = DimensionCopyGeometry.Along(witnesses);
                    span = new CopySpan(line, alongs.Min(), alongs.Max());
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                signature = null;
                logger.LogWarning(
                    ex,
                    "Copy: dimension {DimensionId} in view {ViewId} has no signature.",
                    ElementIdHelper.GetRaw(dimension.Id),
                    ElementIdHelper.GetRaw(target.Id));
            }

            result.Add(new CopyExistingChain(ElementIdHelper.GetRaw(dimension.Id), source, signature, span));
        }

        return result;
    }
}
