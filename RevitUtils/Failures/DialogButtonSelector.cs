namespace RevitUtils.Failures;

// Чистый выбор кнопки диалога без Win32: предпочитаемый и дефолтный ControlId,
// затем единственная известная подпись. Неоднозначность — отказ от клика.
internal static class DialogButtonSelector
{
    internal static readonly string[] KnownButtonTexts =
    [
        "OK",
        "Закрыть",
        "Продолжить",
        "Открыть",
        "Всегда загружать",
        "Игнорировать и продолжить открытие проекта",
        "Удалить размер(ы)",
        "Нет",
        "Не сохранять проект",
        "Освободить все элементы и рабочие наборы",
        "Освободить элементы и рабочие наборы",
        "Освободить неизмененные элементы и рабочие наборы",
    ];

    internal static int? GetPreferredControlId(string dialogId) => dialogId switch
    {
        "TaskDialog_Missing_Third_Party_Updater" => 1001,
        "TaskDialog_Location_Position_Changed" => 1002,
        _ => null,
    };

    internal static DialogButtonInfo? SelectButton(IReadOnlyList<DialogButtonInfo> buttons, int? preferredControlId, int? defaultControlId)
    {
        DialogButtonInfo[] available = buttons.Where(button => button.IsEnabled && button.IsVisible).ToArray();

        DialogButtonInfo? selected = FindSingleByControlId(available, preferredControlId)
            ?? FindSingleByControlId(available, defaultControlId);

        if (selected is not null || available.Length == 1)
        {
            return selected ?? available[0];
        }

        foreach (string knownText in KnownButtonTexts)
        {
            DialogButtonInfo[] matches = available
                .Where(button => string.Equals(NormalizeButtonText(button.Text), knownText, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (matches.Length == 1)
            {
                return matches[0];
            }
        }

        return null;
    }

    internal static string NormalizeButtonText(string text) => text.Replace("&", string.Empty).Trim();

    private static DialogButtonInfo? FindSingleByControlId(IReadOnlyList<DialogButtonInfo> buttons, int? controlId)
    {
        if (!controlId.HasValue)
        {
            return null;
        }

        DialogButtonInfo[] matches = buttons.Where(button => button.ControlId == controlId.Value).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    // WHY: «Да»/Yes нельзя класть в KnownButtonTexts — SelectButton тогда предпочтёт Да вместо Нет.
    private static bool IsChoiceButtonLabel(string normalized) =>
        string.Equals(normalized, "Да", StringComparison.OrdinalIgnoreCase)
        || string.Equals(normalized, "Yes", StringComparison.OrdinalIgnoreCase)
        || string.Equals(normalized, "No", StringComparison.OrdinalIgnoreCase);

    internal static bool IsChoiceOrKnownButton(string normalized) =>
        IsChoiceButtonLabel(normalized) || KnownButtonTexts.Contains(normalized, StringComparer.OrdinalIgnoreCase);
}
