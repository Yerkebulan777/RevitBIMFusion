namespace FamilyAutoValidator.Core;

/// <summary>Коды определяют итог строки отчёта, текст отображает полученные статусы.</summary>
public static class FmEntryStatus
{
    public static string GetTypeStatus(FmFamilyEntry family, FmTypeSize? type)
    {
        return string.Join("; ", GetStatuses(family, type).Select(status => GetText(status.Code)));
    }

    internal static IReadOnlyList<(int Code, int? MustUpdateStatus)> GetStatuses(FmFamilyEntry family, FmTypeSize? type)
    {
        if (type?.ValidationStatuses is { Count: > 0 } statuses)
        {
            return statuses;
        }

        int status = family.Status;
        if (family.IsTypeSize)
        {
            status = family.Status == (int)FmValidationStatus.RegisteredAndRelevant
                ? (int)FmValidationStatus.TypeSizeRegistered
                : (int)FmValidationStatus.TypeSizeNotRegistered;
        }

        return [(status, null)];
    }

    internal static bool IsIgnored(IReadOnlyList<(int Code, int? MustUpdateStatus)> statuses)
    {
        return statuses.All(status => status.Code == (int)FmValidationStatus.Ignored);
    }

    internal static string GetText(int code)
    {
        string text = FmValidationStatusText.GetText(code);
        return text.Length > 0 ? text : $"Неизвестный статус ({code})";
    }
}
