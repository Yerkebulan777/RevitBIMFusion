namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelApply
{
    internal static bool HasStableKeys(LabelCandidate candidate) => candidate.TextKey.Contains(":") && candidate.CandidateKey.Contains(":");

    internal static LabelCandidate ObserveActual(LabelCandidate intended, LabelPoint actual, LabelPoint? elbow = null, LabelPoint? end = null)
    {
        LabelPoint delta = actual - intended.Position;
        bool verified = !intended.HasLeader || (elbow is not null && end is not null);
        return intended with
        {
            Position = actual,
            Box = new LabelBox(intended.Box.MinX + delta.X, intended.Box.MinY + delta.Y, intended.Box.MaxX + delta.X, intended.Box.MaxY + delta.Y),
            Elbow = verified ? elbow ?? actual : actual,
            End = verified ? end ?? actual : actual,
            LeaderPathVerified = verified,
        };
    }

    internal static bool Preview(IReadOnlyList<LabelCandidate> chosen, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        for (int i = 0; i < chosen.Count; i++)
        {
            LabelCandidate candidate = chosen[i];
            if (!HasStableKeys(candidate))
            {
                return false;
            }

            IReadOnlyList<LabelBox> boxes = i < obstacles.Count ? obstacles[i] : [];
            for (int obstacle = 0; obstacle < boxes.Count; obstacle++)
            {
                if (LabelGeometry.IntersectsObstacle(candidate, boxes[obstacle]))
                {
                    return false;
                }
            }

            for (int previous = 0; previous < i; previous++)
            {
                if (LabelGeometry.Blocks(candidate, chosen[previous]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static bool MatchesForecast(LabelCandidate intended, LabelCandidate actual)
    {
        if ((intended.Position - actual.Position).Length > LabelLayoutConfig.ApplyToleranceFt)
        {
            return false;
        }

        if (intended.HasLeader != actual.HasLeader)
        {
            return false;
        }

        if (!intended.HasLeader || !actual.LeaderPathVerified)
        {
            return true;
        }

        return (intended.Origin - actual.Origin).Length <= LabelLayoutConfig.ApplyToleranceFt
            && (intended.Elbow - actual.Elbow).Length <= LabelLayoutConfig.ApplyToleranceFt
            && (intended.End - actual.End).Length <= LabelLayoutConfig.ApplyToleranceFt;
    }

    internal static bool Restored(IReadOnlyList<LabelCandidate> snapshots, IReadOnlyList<LabelCandidate?> actuals)
    {
        if (snapshots.Count != actuals.Count)
        {
            return false;
        }

        for (int i = 0; i < snapshots.Count; i++)
        {
            if (actuals[i] is not { } actual || (snapshots[i].Position - actual.Position).Length > LabelLayoutConfig.ApplyToleranceFt)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ValidateTogether(IReadOnlyList<LabelCandidate> actuals, IReadOnlyList<LabelBox> obstacles)
    {
        for (int i = 0; i < actuals.Count; i++)
        {
            LabelCandidate candidate = actuals[i];
            for (int obstacle = 0; obstacle < obstacles.Count; obstacle++)
            {
                if (LabelGeometry.IntersectsObstacle(candidate, obstacles[obstacle]))
                {
                    return false;
                }
            }

            for (int previous = 0; previous < i; previous++)
            {
                if (LabelGeometry.Conflicts(candidate, actuals[previous]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static LabelApplyComponentResult Decide(
        LabelComponentPlan plan,
        IReadOnlyList<LabelCandidate> snapshots,
        IReadOnlyList<LabelCandidate?> actuals,
        IReadOnlyList<bool> written,
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles,
        IReadOnlyList<LabelCandidate> environment)
    {
        var unresolved = new List<string>();
        bool complete = true;
        var chosen = new List<LabelCandidate>(plan.Chosen.Count);
        for (int i = 0; i < plan.Chosen.Count; i++)
        {
            if (plan.Chosen[i] is not { } candidate)
            {
                complete = false;
                unresolved.Add(plan.TextKeys[i]);
                continue;
            }

            chosen.Add(candidate);
        }

        bool anyWrite = false;
        for (int i = 0; i < written.Count; i++)
        {
            anyWrite |= written[i];
        }

        if (!complete)
        {
            if (anyWrite)
            {
                return Failed(plan, snapshots, actuals, plan.TextKeys, LabelRejectReason.RevitWriteFailure);
            }

            return new LabelApplyComponentResult(
                plan.ComponentKey,
                LabelApplyStatus.NotApplied,
                false,
                unresolved,
                SearchStatus: plan.SearchStatus,
                RejectReason: plan.RejectReason == LabelRejectReason.None ? LabelRejectReason.NoCandidate : plan.RejectReason);
        }

        if (chosen.Count > 0 && !Preview(chosen, obstacles))
        {
            return Failed(plan, snapshots, actuals, plan.TextKeys, LabelRejectReason.PairConflict);
        }

        for (int i = 0; i < chosen.Count; i++)
        {
            bool needsWrite = chosen[i].HasLeader;
            if (needsWrite && (i >= written.Count || !written[i]))
            {
                return Failed(plan, snapshots, actuals, plan.TextKeys, LabelRejectReason.RevitWriteFailure);
            }

            if (actuals[i] is not { } actual || !MatchesForecast(chosen[i], actual))
            {
                return Failed(plan, snapshots, actuals, plan.TextKeys, LabelRejectReason.ApplyMismatch);
            }

            for (int other = 0; other < environment.Count; other++)
            {
                if (LabelGeometry.Conflicts(actual, environment[other]))
                {
                    return Failed(plan, snapshots, actuals, plan.TextKeys, LabelRejectReason.PairConflict);
                }
            }
        }

        var applied = new LabelCandidate[chosen.Count];
        bool leaderPathUnverified = false;
        for (int i = 0; i < chosen.Count; i++)
        {
            applied[i] = actuals[i]!;
            leaderPathUnverified |= applied[i].HasLeader && !applied[i].LeaderPathVerified;
        }

        if (!Preview(applied, obstacles))
        {
            return Failed(plan, snapshots, actuals, plan.TextKeys, LabelRejectReason.ApplyMismatch);
        }

        return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.AppliedValidated, false, [], leaderPathUnverified, plan.SearchStatus);
    }

    internal static LabelApplyComponentResult ConfirmReset(
        LabelComponentPlan plan,
        IReadOnlyList<LabelCandidate> snapshots,
        IReadOnlyList<LabelCandidate?> actuals,
        bool resetCommitted)
    {
        if (!resetCommitted || !ReadAll(actuals, snapshots.Count))
        {
            return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.ApplyFailure, true, plan.TextKeys, SearchStatus: plan.SearchStatus, RejectReason: LabelRejectReason.RevitWriteFailure);
        }

        return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.ResetToStaff, false, plan.TextKeys, SearchStatus: plan.SearchStatus);
    }

    internal static LabelViewApplyResult Summarize(IReadOnlyList<LabelApplyComponentResult> components, bool abortTransaction)
    {
        int unresolved = 0;
        int resetCount = 0;
        bool anyFailure = false;
        bool anyNotApplied = false;
        bool anyApplied = false;
        bool anyReset = false;
        bool restoreFailed = abortTransaction;
        bool searchLimited = false;
        for (int i = 0; i < components.Count; i++)
        {
            LabelApplyComponentResult component = components[i];
            restoreFailed |= component.RestoreFailed;
            searchLimited |= component.SearchStatus == LabelSolveStatus.TimeLimit;
            if (component.Status == LabelApplyStatus.ApplyFailure)
            {
                anyFailure = true;
                unresolved += component.UnresolvedTextKeys.Count;
            }
            else if (component.Status == LabelApplyStatus.NotApplied)
            {
                anyNotApplied = true;
                unresolved += component.UnresolvedTextKeys.Count;
            }
            else if (component.Status == LabelApplyStatus.ResetToStaff)
            {
                anyReset = true;
                resetCount += component.UnresolvedTextKeys.Count;
            }
            else
            {
                anyApplied = true;
            }
        }

        if (restoreFailed)
        {
            return new LabelViewApplyResult(false, false, true, unresolved, "Раскладка отменена: не удалось восстановить исходное состояние или подтвердить геометрию между компонентами.", components);
        }

        if (anyFailure && anyApplied)
        {
            return new LabelViewApplyResult(false, true, false, unresolved, "Часть компонент применена. Отклонённые компоненты восстановлены к исходным позициям.", components);
        }

        if (anyFailure)
        {
            return new LabelViewApplyResult(false, false, false, unresolved, "Не удалось применить раскладку размерного текста. Отклонённые компоненты восстановлены.", components);
        }

        if (anyReset && !anyFailure && !anyNotApplied)
        {
            return new LabelViewApplyResult(false, true, false, 0, $"Для {resetCount} размерных подписей выполнен сброс в штатное положение Revit.", components);
        }

        if (components.Count == 0 || (anyApplied && !anyNotApplied && !anyReset))
        {
            return new LabelViewApplyResult(true, false, false, 0, string.Empty, components);
        }

        string message = searchLimited
            ? "Поиск раскладки остановился по лимиту времени или ресурсов. Отсутствие места не доказано."
            : $"Для {unresolved} размерных подписей не найдено допустимое размещение.";
        if (anyReset)
        {
            message += $" Для {resetCount} размерных подписей выполнен сброс в штатное положение Revit.";
        }

        return new LabelViewApplyResult(false, true, false, unresolved, message, components);
    }

    private static LabelApplyComponentResult Failed(
        LabelComponentPlan plan,
        IReadOnlyList<LabelCandidate> snapshots,
        IReadOnlyList<LabelCandidate?> actuals,
        IReadOnlyList<string> unresolved,
        LabelRejectReason reason)
    {
        bool restoreFailed = !Restored(snapshots, actuals);
        return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.ApplyFailure, restoreFailed, unresolved, SearchStatus: plan.SearchStatus, RejectReason: reason);
    }

    private static bool ReadAll(IReadOnlyList<LabelCandidate?> actuals, int count)
    {
        if (actuals.Count != count)
        {
            return false;
        }

        for (int i = 0; i < actuals.Count; i++)
        {
            if (actuals[i] is null)
            {
                return false;
            }
        }

        return true;
    }
}
