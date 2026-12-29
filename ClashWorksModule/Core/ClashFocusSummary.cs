namespace ClashWorksModule.Core;

internal sealed record ClashFocusSummaryInput(
    string ClashName,
    bool HasLocalGeometry,
    int LocalCount,
    int LinkedCount,
    bool HasOverlay,
    string[] ClosedWorksets,
    bool BlockedByView,
    int MissingInLoadedLinkCount,
    bool Zoomed,
    int AutoLoadedLinks,
    string? AddedLinkFileName,
    bool HasOtherSkippedLocal,
    string? BlockerNote,
    bool Diagnostic,
    string? ReplacementNote);

internal static class ClashFocusSummary
{
    public static (string Text, ClashMessageSeverity Severity) Format(ClashFocusSummaryInput input)
    {
        ClashMessageSeverity severity = input.HasLocalGeometry
            ? ClashMessageSeverity.Info
            : ClashMessageSeverity.Warning;

        string summary = (input.HasLocalGeometry, input.LocalCount > 0, input.LinkedCount > 0) switch
        {
            (true, _, true) => $"{input.ClashName} · в модели: {input.LocalCount}, в связи: {input.LinkedCount}",
            (true, _, false) => $"{input.ClashName} · выбрано: {input.LocalCount}",
            (false, true, true) => $"{input.ClashName} · по точке конфликта (нет геометрии в модели, в связи: {input.LinkedCount})",
            (false, true, false) => $"{input.ClashName} · по точке конфликта (нет геометрии в модели)",
            (false, false, true) => $"{input.ClashName} · по точке конфликта (в модели не найден, в связи: {input.LinkedCount})",
            (false, false, false) => $"{input.ClashName} · по точке конфликта (элементы не найдены)",
        };

        if (input.LinkedCount > 0 && !input.HasOverlay)
        {
            summary += " · нет геометрии в связи";
            severity = ClashMessageSeverity.Warning;
        }
        if (input.ClosedWorksets.Length > 0)
        {
            summary += $" · закрыт рабочий набор: {string.Join(", ", input.ClosedWorksets)}";
            severity = ClashMessageSeverity.Warning;
        }
        if (input.BlockedByView)
        {
            summary += " · элемент скрыт на виде";
            severity = ClashMessageSeverity.Warning;
        }
        if ((input.HasLocalGeometry || input.LocalCount > 0 || input.LinkedCount > 0) && input.MissingInLoadedLinkCount > 0)
        {
            summary += " · элемент не найден в связи";
            severity = ClashMessageSeverity.Warning;
        }
        if (!input.Zoomed)
        {
            summary += " · вид не приближен";
        }
        if (input.AutoLoadedLinks > 0)
        {
            summary += $" · загружена связь: {input.AutoLoadedLinks}";
        }
        if (input.AddedLinkFileName is { Length: > 0 })
        {
            summary += $" · подключена связь: {input.AddedLinkFileName}";
        }
        if (input.HasLocalGeometry && input.HasOtherSkippedLocal)
        {
            summary += " · не все элементы в модели";
            severity = ClashMessageSeverity.Warning;
        }
        if (input.BlockerNote is { Length: > 0 })
        {
            summary += $" · {input.BlockerNote}";
        }
        if (input.Diagnostic)
        {
            summary += " · показана другая пара";
            severity = ClashMessageSeverity.Warning;
        }
        if (input.ReplacementNote is { Length: > 0 })
        {
            summary += $" · {input.ReplacementNote}";
            severity = ClashMessageSeverity.Warning;
        }
        if (!input.Zoomed)
        {
            severity = ClashMessageSeverity.Error;
        }

        return (summary, severity);
    }
}
