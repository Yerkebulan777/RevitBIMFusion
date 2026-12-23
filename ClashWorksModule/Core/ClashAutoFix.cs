using System.Text;

namespace ClashWorksModule.Core;

internal enum ClashAutoFixOutcome
{
    Created,
    Updated,
    Merged,
    Joined,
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
    public int WallPairCount => Candidates.Count(issue => issue.IsWallPair);

    public string FormatConfirmationMessage()
    {
        var text = new StringBuilder();
        string modeLabel = LocalHostMode == ClashOpeningMode.Task
            ? "Создание заданий"
            : "Вырезание отверстий";
        text.AppendLine($"Режим: {modeLabel}");
        string candidatesLine = WallCandidateCount > 0 && FloorCandidateCount > 0
            ? $"Будет обработано коллизий («Вырезать»): {Candidates.Count} (стен: {WallCandidateCount}, перекрытий: {FloorCandidateCount})"
            : FloorCandidateCount > 0
                ? $"Будет обработано коллизий (перекрытия «Вырезать»): {Candidates.Count}"
                : $"Будет обработано коллизий (стены «Вырезать»): {Candidates.Count}";
        text.AppendLine(candidatesLine);
        if (WallPairCount > 0)
        {
            text.AppendLine($"Из них пар стен (объединение): {WallPairCount}");
        }

        AppendSkip(text, "Конструкции «Пропустить»", SkippedWallSkipCount);
        AppendSkip(text, "Конструкции «Вручную»", SkippedWallManualCount);
        AppendSkip(text, "Прочие конструкции", SkippedNonWallCount);
        AppendSkip(text, "Активн. / Проанализировано / Подтверждено", SkippedBlockedStatusCount);
        AppendSkip(text, "Без связи", SkippedMissingLinkCount);
        AppendSkip(text, "Исправлено", SkippedResolvedCount);
        AppendSkip(text, "Неполные данные", SkippedIncompleteCount);

        text.AppendLine();
        text.AppendLine(MarkResolved
            ? "После обработки успешно исправленные коллизии получат статус «Исправлено» в HTML (с проверкой пересечения для отверстий)."
            : "Статусы в HTML-отчёте изменяться не будут.");
        text.AppendLine();
        text.Append("Запустить автоматическое исправление?");
        return text.ToString();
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
    ClashAutoFixOutcome Outcome,
    string Message,
    bool ReadyToResolve = false,
    bool ResolutionCheckFailed = false,
    long? ElementId = null,
    bool Aborted = false);

internal sealed class ClashAutoFixSummary(int total)
{
    public int Total { get; } = total;
    public int Processed { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Merged { get; set; }
    public int Joined { get; set; }
    public int AlreadyCurrent { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int ResolutionCheckFailed { get; set; }
    public int MarkedResolved { get; set; }
    public bool Cancelled { get; set; }
    public bool HtmlSaveError { get; set; }

    public bool HasModelChanges => Created + Updated + Merged + Joined > 0;

    public ClashMessageSeverity Severity =>
        Failed > 0 || HtmlSaveError
            ? ClashMessageSeverity.Error
            : Cancelled || Skipped > 0 || ResolutionCheckFailed > 0
                ? ClashMessageSeverity.Warning
                : ClashMessageSeverity.Info;

    public void Record(ClashAutoFixStepResult result)
    {
        Processed++;
        switch (result.Outcome)
        {
            case ClashAutoFixOutcome.Created:
                Created++;
                break;
            case ClashAutoFixOutcome.Updated:
                Updated++;
                break;
            case ClashAutoFixOutcome.Merged:
                Merged++;
                break;
            case ClashAutoFixOutcome.Joined:
                Joined++;
                break;
            case ClashAutoFixOutcome.AlreadyCurrent:
                AlreadyCurrent++;
                break;
            case ClashAutoFixOutcome.Skipped:
                Skipped++;
                break;
            default:
                Failed++;
                break;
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
        AddPart(parts, "стены объединены", Joined);
        AddPart(parts, "уже актуально", AlreadyCurrent);
        AddPart(parts, "статус «Исправлено»", MarkedResolved);
        AddPart(parts, "не подтверждено пересечение", ResolutionCheckFailed);
        AddPart(parts, "пропущено", Skipped);
        AddPart(parts, "ошибок", Failed);

        string header = Cancelled ? "Автоисправление остановлено" : "Автоисправление завершено";
        string summary = $"{header}: {string.Join(", ", parts)}.";
        if (HtmlSaveError)
        {
            summary += " Не удалось сохранить статусы в HTML-отчёт.";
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
            // A wall pair is skipped if either wall says so, and needs one wall in «Вырезать».
            ClashWallGroup group = !issue.IsWallPair ? issue.WallGroup
                : issue.WallGroup == ClashWallGroup.Skip || issue.SecondWallGroup == ClashWallGroup.Skip ? ClashWallGroup.Skip
                : issue.WallGroup == ClashWallGroup.Cut || issue.SecondWallGroup == ClashWallGroup.Cut ? ClashWallGroup.Cut
                : ClashWallGroup.Manual;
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

        ClashIssue[] ordered = candidates
            .OrderBy(issue => issue.HostKind)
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
