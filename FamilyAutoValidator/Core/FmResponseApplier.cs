namespace FamilyAutoValidator.Core;

/// <summary>Применение ответа сервера к собранным семействам (порт WebCheckerModel.Check / GetUniqueTypes).</summary>
public static class FmResponseApplier
{
    public static void Apply(IReadOnlyList<FmFamilyEntry> families, FmValidationRequest response)
    {
        ILookup<string, FmFamilyEntry> byName = families.ToLookup(family => family.FamilyName, StringComparer.Ordinal);
        foreach (FmFamilyEntry responseFamily in response.Families ?? [])
        {
            List<FmFamilyEntry> matches = byName[responseFamily.FamilyName]
                .Where(family => (!responseFamily.ReportedIsTypeSize.HasValue || family.IsTypeSize == responseFamily.ReportedIsTypeSize.Value)
                    && (string.IsNullOrEmpty(responseFamily.RevitCategoryName) || family.RevitCategoryName == responseFamily.RevitCategoryName))
                .Take(2)
                .ToList();
            if (matches.Count != 1)
            {
                continue;
            }

            FmFamilyEntry entry = matches[0];
            bool hasTypeError = (responseFamily.Types ?? []).Any(type => FmValidationStatusText.IsError(type.Status, type.MustUpdateStatus));

            // Несенс-ответ (version == 0): семейство не распознано — регистрационные данные обнуляются.
            entry.RegNumber = responseFamily.Version == 0 ? Guid.Empty : responseFamily.RegNumber;
            if (responseFamily.Version == 0)
            {
                entry.Version = 0;
                entry.CurrentVersion = 0;
            }
            else
            {
                entry.CurrentVersion = responseFamily.CurrentVersion;
            }
            entry.Url = responseFamily.Url;
            entry.WikiUrl = responseFamily.WikiUrl;
            entry.Remark = responseFamily.Remark;
            entry.StatusList = responseFamily.StatusList;
            MergeTypeStatuses(entry, responseFamily);
            entry.Status = hasTypeError ? (int)FmValidationStatus.NotRegistered : (int)FmValidationStatus.RegisteredAndRelevant;
        }
    }

    /// <summary>Сохраняет все коды ответа по каждому собранному типоразмеру.</summary>
    private static void MergeTypeStatuses(FmFamilyEntry entry, FmFamilyEntry responseFamily)
    {
        if (responseFamily.Types is not { Count: > 0 })
        {
            return;
        }

        foreach (FmTypeSize type in entry.Types)
        {
            List<FmTypeSize> matches = responseFamily.Types.Where(response => response.Name == type.Name).ToList();
            if (matches.Count == 0)
            {
                continue;
            }

            type.ValidationStatuses = [.. matches.Select(match => (match.Status, match.MustUpdateStatus))];
            type.StatusOfClassAndCity = matches[0].StatusOfClassAndCity;
        }
    }
}
