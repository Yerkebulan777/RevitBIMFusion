namespace FamilyAutoValidator.Core;

/// <summary>Единые правила статуса строки отчёта (порт WebCheckerModel.TypeStatusText / IsIgnoredText / IsOkText). Используются и листами отчёта, и сводкой.</summary>
public static class FmEntryStatus
{
    public static string GetTypeStatus(FmFamilyEntry family, FmTypeSize? type)
    {
        if (type is null)
        {
            return GetFamilyStatus(family);
        }

        string typeError = type.StatusError?.Trim().TrimEnd(';').Trim() ?? string.Empty;
        return typeError.Length > 0 ? typeError : GetFamilyStatus(family);
    }

    private static string GetFamilyStatus(FmFamilyEntry family) => family.IsTypeSize
        ? FmValidationStatusText.GetText(family.Status == (int)FmValidationStatus.RegisteredAndRelevant ? 10 : 6)
        : FmValidationStatusText.GetText(family.Status);

    public static bool IsIgnored(string status) => status is not null && ContainsStatus(status, "Игнорирован");

    public static bool IsOk(string status)
    {
        return string.IsNullOrEmpty(status)
            || ContainsStatus(status, "валидно")
            || ContainsStatus(status, "Типоразмер зарегистрирован в базе")
            || IsIgnored(status);
    }

    private static bool ContainsStatus(string status, string text)
    {
#if NET8_0_OR_GREATER
        return status.Contains(text, StringComparison.OrdinalIgnoreCase);
#else
        return status.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
#endif
    }
}
