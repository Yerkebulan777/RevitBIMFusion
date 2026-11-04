using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelApply
{
    private readonly record struct ConfirmedLabel(LabelCandidate Placement, bool Applied, double MismatchMm, bool Unread);

    internal static (int U, int C, int Unread) MeasureAppliedLayout(IReadOnlyList<LabelCandidate> snapshots, LabelLayoutResult result, LabelViewApplyResult applied, Func<int, LabelPoint?> readPosition, Func<int, LabelCandidate, int> obstacleHits)
    {
        var appliedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < result.Plans.Count && i < applied.Components.Count; i++)
        {
            if (!applied.AbortTransaction && applied.Components[i].Status == LabelApplyStatus.AppliedValidated)
            {
                appliedKeys.UnionWith(result.Plans[i].TextKeys);
            }
        }

        var labels = new ConfirmedLabel[snapshots.Count];
        for (int i = 0; i < snapshots.Count; i++)
        {
            LabelCandidate? chosen = i < result.Placements.Length ? result.Placements[i] : null;
            LabelCandidate placement = chosen ?? snapshots[i];
            LabelPoint? position = readPosition(i);
            ConfirmedLabel actual = ReadAppliedPosition(position, placement);
            labels[i] = actual with { Applied = appliedKeys.Contains(snapshots[i].TextKey) && chosen is not null };
        }

        LabelCandidate[] placements = [.. labels.Select(static label => label.Placement)];
        int conflicts = LabelGeometry.CountConflicts(placements, obstacleHits);
        int unresolved = labels.Count(static label => !label.Applied || label.MismatchMm > 0 || label.Unread);
        return (unresolved, conflicts, labels.Count(static label => label.Unread));
    }

    internal static LabelViewApplyResult ApplyPlannedPositions(
        IReadOnlyList<LabelComponentPlan> plans,
        Func<string, LabelCandidate?> getSnapshot,
        Func<string, LabelCandidate, bool> tryWrite)
    {
        var components = new List<LabelApplyComponentResult>(plans.Count);
        bool abort = false;
        foreach (LabelComponentPlan plan in plans)
        {
            if (abort)
            {
                components.Add(new LabelApplyComponentResult(LabelApplyStatus.NotApplied, false, plan.TextKeys));
                continue;
            }

            LabelApplyComponentResult component = ApplyComponent(plan, getSnapshot, tryWrite);
            components.Add(component);
            abort = component.AbortGroup;
        }

        return SummarizeResults(components, abort);
    }

    private static LabelApplyComponentResult ApplyComponent(
        LabelComponentPlan plan,
        Func<string, LabelCandidate?> getSnapshot,
        Func<string, LabelCandidate, bool> tryWrite)
    {
        if (plan.Chosen.Count != plan.TextKeys.Count)
        {
            return new LabelApplyComponentResult(LabelApplyStatus.ApplyFailure, false, plan.TextKeys, LabelRejectReason.ApplyMismatch);
        }

        var snapshots = new LabelCandidate[plan.TextKeys.Count];
        for (int i = 0; i < plan.TextKeys.Count; i++)
        {
            LabelCandidate? snapshot = getSnapshot(plan.TextKeys[i]);
            if (snapshot is null)
            {
                return new LabelApplyComponentResult(LabelApplyStatus.ApplyFailure, false, plan.TextKeys, LabelRejectReason.ApplyMismatch);
            }

            snapshots[i] = snapshot;
        }

        List<string> unresolved = [.. plan.TextKeys.Where((_, i) => plan.Chosen[i] is null)];
        if (unresolved.Count > 0)
        {
            return new LabelApplyComponentResult(
                LabelApplyStatus.NotApplied,
                false,
                unresolved,
                RejectReason: plan.RejectReason == LabelRejectReason.None ? LabelRejectReason.NoCandidate : plan.RejectReason);
        }

        for (int i = 0; i < plan.Chosen.Count; i++)
        {
            LabelCandidate candidate = plan.Chosen[i]!;
            if (candidate.HasLeader
                && (candidate.Position - snapshots[i].Position).Length > LabelLayoutConfig.ApplyTolerance
                && !tryWrite(plan.TextKeys[i], candidate))
            {
                return new LabelApplyComponentResult(LabelApplyStatus.ApplyFailure, true, plan.TextKeys, LabelRejectReason.RevitWriteFailure);
            }
        }

        return new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, []);
    }

    internal static LabelViewApplyResult SummarizeResults(IReadOnlyList<LabelApplyComponentResult> components, bool abortTransaction)
    {
        int unresolved = 0;
        bool anyFailure = false;
        bool anyNotApplied = false;
        bool anyApplied = false;
        bool abort = abortTransaction;
        LabelRejectReason blockedReason = LabelRejectReason.None;
        for (int i = 0; i < components.Count; i++)
        {
            LabelApplyComponentResult component = components[i];
            abort |= component.AbortGroup;
            if (component.Status == LabelApplyStatus.AppliedValidated)
            {
                anyApplied = true;
                continue;
            }

            unresolved += component.UnresolvedTextKeys.Count;
            if (blockedReason == LabelRejectReason.None)
            {
                blockedReason = component.RejectReason;
            }

            if (component.Status == LabelApplyStatus.ApplyFailure)
            {
                anyFailure = true;
            }
            else
            {
                anyNotApplied = true;
            }
        }

        if (abort)
        {
            return new LabelViewApplyResult(false, false, true, unresolved, "Раскладка отменена: не удалось записать TextPosition.", components);
        }

        if (anyFailure && anyApplied)
        {
            return new LabelViewApplyResult(false, true, false, unresolved, "Часть компонент применена.", components);
        }

        if (anyFailure)
        {
            return new LabelViewApplyResult(false, false, false, unresolved, "Не удалось применить раскладку размерного текста.", components);
        }

        if (components.Count == 0 || (anyApplied && !anyNotApplied))
        {
            return new LabelViewApplyResult(true, false, false, 0, string.Empty, components);
        }

        return new LabelViewApplyResult(false, true, false, unresolved, DescribeUnresolvedLabels(unresolved, blockedReason), components);
    }

    private static ConfirmedLabel ReadAppliedPosition(LabelPoint? position, LabelCandidate chosen)
    {
        if (position is not LabelPoint read)
        {
            return new ConfirmedLabel(chosen, true, 0, true);
        }

        double distance = (read - chosen.Position).Length;
        if (distance <= LabelLayoutConfig.ApplyTolerance)
        {
            return new ConfirmedLabel(chosen, true, 0, false);
        }

        LabelCandidate actual = LabelForecast.WithActualPosition(chosen, read);
        double mismatchMm = UnitManager.FootToMm(distance);
        return new ConfirmedLabel(actual, true, mismatchMm, false);
    }

    private static string DescribeUnresolvedLabels(int unresolved, LabelRejectReason reason)
    {
        string text = "Для " + unresolved + " размерных подписей не найдено допустимое размещение";
        return reason switch
        {
            LabelRejectReason.ObstacleBlocked => text + " (препятствие).",
            LabelRejectReason.TextBlocked => text + " (мешают другие подписи).",
            LabelRejectReason.NoCandidate => text + " (нет слота).",
            LabelRejectReason.ApplyMismatch => text + " (сбой ключей).",
            LabelRejectReason.RevitWriteFailure => text + " (не записан TextPosition).",
            _ => text + ".",
        };
    }
}
