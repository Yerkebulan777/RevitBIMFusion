using System.Text;

namespace ClashWorksModule.Core;

internal enum ClashFixOutcome
{
    Created,
    Updated,
    Merged,
    Joined,
    Trimmed,
    AlreadyCurrent,
    Skipped,
    Failed,
}

internal sealed record ClashAutoFixPlan(
    IReadOnlyList<ClashIssue> Candidates,
    int WallCandidateCount,
    int FloorCandidateCount,
    int SkippedWallSkipCount,
    int SkippedWallManualCount,
    int SkippedNonWallCount,
    int SkippedBlockedStatusCount,
    int SkippedMissingLinkCount,
    int SkippedResolvedCount,
    int SkippedIncompleteCount,
    ClashOpeningMode LocalHostMode,
    bool MarkResolved)
{
    public int HostPairCount => Candidates.Count(issue => issue.IsHostPair);

    public string FormatConfirmationMessage()
    {
        var text = new StringBuilder();
        string modeLabel = LocalHostMode == ClashOpeningMode.Task
            ? "Создание заданий"
            : "Вырезание отверстий";
        text.AppendLine($"Режим: {modeLabel}");
        string candidatesLine = WallCandidateCount > 0 && FloorCandidateCount > 0
            ? $"Коллизий: {Candidates.Count} (стен: {WallCandidateCount}, перекрытий: {FloorCandidateCount})"
            : FloorCandidateCount > 0
                ? $"Коллизий (перекрытия): {Candidates.Count}"
                : $"Коллизий (стены): {Candidates.Count}";
        text.AppendLine(candidatesLine);
        if (HostPairCount > 0)
        {
            text.AppendLine($"Пар конструкций: {HostPairCount}");
        }

        AppendSkips(text);

        text.AppendLine();
        text.AppendLine(MarkResolved
            ? "Исправленные получат статус «Исправлено»."
            : "Статусы не изменятся.");
        text.AppendLine();
        text.Append("Запустить?");
        return text.ToString();
    }

    /// <summary>Nothing was left out for a reason the user still has to deal with: every clash is fixed or there is none.</summary>
    public bool NothingLeftToFix =>
        SkippedWallSkipCount + SkippedWallManualCount + SkippedNonWallCount
        + SkippedBlockedStatusCount + SkippedMissingLinkCount + SkippedIncompleteCount == 0;

    public string FormatEmptyMessage()
    {
        var text = new StringBuilder();
        text.AppendLine(NothingLeftToFix ? "Всё чисто! Исправлять нечего." : "Исправлять нечего.");
        AppendSkips(text);
        return text.ToString().TrimEnd();
    }

    private void AppendSkips(StringBuilder text)
    {
        AppendSkip(text, "Конструкции «Пропустить»", SkippedWallSkipCount);
        AppendSkip(text, "Конструкции «Вручную»", SkippedWallManualCount);
        AppendSkip(text, "Прочие конструкции", SkippedNonWallCount);
        AppendSkip(text, "Активн. / Проанализировано / Подтверждено", SkippedBlockedStatusCount);
        AppendSkip(text, "Без связи", SkippedMissingLinkCount);
        AppendSkip(text, "Исправлено", SkippedResolvedCount);
        AppendSkip(text, "Неполные данные", SkippedIncompleteCount);
    }

    private static void AppendSkip(StringBuilder text, string label, int count)
    {
        if (count > 0)
        {
            text.AppendLine($"Пропущено — {label}: {count}");
        }
    }
}

internal sealed record ClashAutoFixStepResult(
    ClashIssue Issue,
    ClashFixOutcome Outcome,
    string Message,
    bool ReadyToResolve = false,
    bool ResolutionCheckFailed = false,
    bool Aborted = false,
    bool Substituted = false,
    bool Forbidden = false);

internal sealed class ClashAutoFixSummary(int total)
{
    public int Total { get; } = total;
    public int Processed { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Merged { get; set; }
    public int Joined { get; set; }
    public int Trimmed { get; set; }
    public int AlreadyCurrent { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int ResolutionCheckFailed { get; set; }
    public int MarkedResolved { get; set; }
    public int MarkedActive { get; set; }
    public bool Cancelled { get; set; }
    public bool HtmlSaveError { get; set; }
    // Clashes fixed against an element the report did not name; the user has to look at each.
    public List<string> SubstitutedClashes { get; } = [];

    public bool HasModelChanges => Created + Updated + Merged + Joined + Trimmed > 0;

    public ClashMessageSeverity Severity =>
        Failed > 0 || HtmlSaveError
            ? ClashMessageSeverity.Error
            : Cancelled || Skipped > 0 || ResolutionCheckFailed > 0 || SubstitutedClashes.Count > 0
                ? ClashMessageSeverity.Warning
                : HasModelChanges || AlreadyCurrent > 0 || MarkedResolved > 0
                    ? ClashMessageSeverity.Success
                    : ClashMessageSeverity.Info;

    public void Record(ClashAutoFixStepResult result)
    {
        Processed++;
        switch (result.Outcome)
        {
            case ClashFixOutcome.Created:
                Created++;
                break;
            case ClashFixOutcome.Updated:
                Updated++;
                break;
            case ClashFixOutcome.Merged:
                Merged++;
                break;
            case ClashFixOutcome.Joined:
                Joined++;
                break;
            case ClashFixOutcome.Trimmed:
                Trimmed++;
                break;
            case ClashFixOutcome.AlreadyCurrent:
                AlreadyCurrent++;
                break;
            case ClashFixOutcome.Skipped:
                Skipped++;
                break;
            default:
                Failed++;
                break;
        }

        if (result.Substituted && result.Outcome is not (ClashFixOutcome.Skipped or ClashFixOutcome.Failed))
        {
            SubstitutedClashes.Add(result.Issue.Name);
        }

        if (result.ResolutionCheckFailed)
        {
            ResolutionCheckFailed++;
        }
    }

    public string FormatSummary()
    {
        var parts = new List<string>
        {
            $"обработано {Processed} из {Total}",
        };
        AddPart(parts, "создано", Created);
        AddPart(parts, "обновлено", Updated);
        AddPart(parts, "объединено", Merged);
        AddPart(parts, "геометрия объединена", Joined);
        AddPart(parts, "стена подрезана", Trimmed);
        AddPart(parts, "уже актуально", AlreadyCurrent);
        AddPart(parts, "статус «Исправлено»", MarkedResolved);
        AddPart(parts, "статус «Активн.»", MarkedActive);
        AddPart(parts, "не прошли проверку", ResolutionCheckFailed);
        AddPart(parts, "пропущено", Skipped);
        AddPart(parts, "ошибок", Failed);

        string header = Cancelled ? "Автоисправление остановлено"
            : Severity == ClashMessageSeverity.Success ? "Отлично! Автоисправление завершено"
            : "Автоисправление завершено";
        string summary = $"{header}: {string.Join(", ", parts)}.";
        if (SubstitutedClashes.Count > 0)
        {
            summary += $" Проверьте замену элементов: {string.Join(", ", SubstitutedClashes)}.";
        }
        if (HtmlSaveError)
        {
            summary += " Статусы не сохранены.";
        }
        return summary;
    }

    private static void AddPart(List<string> parts, string label, int count)
    {
        if (count > 0)
        {
            parts.Add($"{label}: {count}");
        }
    }
}

internal static class ClashAutoFix
{
    public static ClashAutoFixPlan BuildPlan(
        IReadOnlyList<ClashIssue> projectIssues,
        (string ModelName, string ModelPath, string? CentralPath)? projectKey,
        ClashOpeningSettings settings)
    {
        var candidates = new List<ClashIssue>();
        int skippedWallSkip = 0;
        int skippedWallManual = 0;
        int skippedNonWall = 0;
        int skippedBlocked = 0;
        int skippedMissingLink = 0;
        int skippedResolved = 0;
        int skippedIncomplete = 0;

        foreach (ClashIssue issue in projectIssues)
        {
            if (issue.IsInner)
            {
                continue;
            }
            if (issue.Status == ClashStatus.Resolved)
            {
                skippedResolved++;
                continue;
            }
            if (issue.IsLinkMissing)
            {
                skippedMissingLink++;
                continue;
            }
            if (issue.BlocksPlacement)
            {
                skippedBlocked++;
                continue;
            }
            if (issue.FirstElement is null || issue.SecondElement is null)
            {
                skippedIncomplete++;
                continue;
            }
            ClashWallGroup group = issue.IsHostPair
                ? ClashWallJoinRules.PairGroup(issue.WallGroup, issue.SecondHostGroup, issue.SecondHostKind)
                : issue.WallGroup;
            if (group == ClashWallGroup.Skip)
            {
                skippedWallSkip++;
                continue;
            }
            if (group == ClashWallGroup.Manual)
            {
                skippedWallManual++;
                continue;
            }
            if (group != ClashWallGroup.Cut)
            {
                skippedNonWall++;
                continue;
            }

            candidates.Add(issue);
        }

        int floorCandidates = candidates.Count(issue => issue.HostKind == ClashHostKind.Floor);
        int wallCandidates = candidates.Count - floorCandidates;

        // Pairs first: a join or trim changes a wall, so openings must be planned on the final geometry.
        ClashIssue[] ordered = candidates
            .OrderByDescending(issue => issue.IsHostPair)
            .ThenBy(issue => issue.HostKind)
            .ThenBy(issue => LocalElementId(issue, projectKey))
            .ThenBy(issue => issue.ListOrder)
            .ToArray();

        return new ClashAutoFixPlan(
            ordered,
            wallCandidates,
            floorCandidates,
            skippedWallSkip,
            skippedWallManual,
            skippedNonWall,
            skippedBlocked,
            skippedMissingLink,
            skippedResolved,
            skippedIncomplete,
            settings.LocalHostMode,
            settings.AutoFixMarkResolved);
    }

    private static long LocalElementId(
        ClashIssue issue,
        (string ModelName, string ModelPath, string? CentralPath)? projectKey)
    {
        if (projectKey is not { } key)
        {
            return long.MaxValue;
        }
        if (issue.FirstElement is { } first && first.MatchesProject(key.ModelName, key.ModelPath, key.CentralPath))
        {
            return first.Id;
        }
        if (issue.SecondElement is { } second && second.MatchesProject(key.ModelName, key.ModelPath, key.CentralPath))
        {
            return second.Id;
        }
        return long.MaxValue;
    }
}
