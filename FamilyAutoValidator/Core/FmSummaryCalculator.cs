namespace FamilyAutoValidator.Core;

/// <summary>Подсчёт итогов валидации (порт подсчёта ExportLastReport: игнорируемые не считаются, процент — доля без ошибок).</summary>
public static class FmSummaryCalculator
{
    public static FmValidationSummary Compute(IReadOnlyList<FmFamilyEntry> families)
    {
        int familyCount = 0;
        int familyErrors = 0;
        int typeSizeCount = 0;
        int typeSizeErrors = 0;
        var causes = new Dictionary<string, (int Families, int TypeSizes)>(StringComparer.OrdinalIgnoreCase);

        foreach (FmFamilyEntry family in families)
        {
            bool allIgnored = true;
            bool hasError = false;
            var familyCauses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (FmTypeSize? type in EnumerateTypes(family))
            {
                IReadOnlyList<(int Code, int? MustUpdateStatus)> statuses = FmEntryStatus.GetStatuses(family, type);
                if (!FmEntryStatus.IsIgnored(statuses))
                {
                    allIgnored = false;
                }

                foreach (string reason in statuses
                    .Where(status => FmValidationStatusText.IsError(status.Code, status.MustUpdateStatus))
                    .Select(status => FmEntryStatus.GetText(status.Code))
                    .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    hasError = true;
                    (int Families, int TypeSizes) count = causes.TryGetValue(reason, out var existing) ? existing : (0, 0);
                    if (!family.IsTypeSize && familyCauses.Add(reason))
                    {
                        count.Families++;
                    }

                    if (type is not null)
                    {
                        count.TypeSizes++;
                    }

                    causes[reason] = count;
                }
            }

            if (allIgnored)
            {
                continue;
            }

            if (family.IsTypeSize)
            {
                typeSizeCount++;
                if (hasError)
                {
                    typeSizeErrors++;
                }
            }
            else
            {
                familyCount++;
                if (hasError)
                {
                    familyErrors++;
                }
            }
        }

        int total = familyCount + typeSizeCount;
        int errors = familyErrors + typeSizeErrors;
        double percent = total == 0 ? 0.0 : Math.Round((total - errors) * 100.0 / total, 2);
        List<FmCauseCount> causeList = [.. causes.Select(pair => new FmCauseCount(pair.Key, pair.Value.Families, pair.Value.TypeSizes)).OrderByDescending(cause => cause.FamilyCount + cause.TypeSizeCount)];
        return new FmValidationSummary
        {
            FamilyCount = familyCount,
            FamilyErrorCount = familyErrors,
            TypeSizeCount = typeSizeCount,
            TypeSizeErrorCount = typeSizeErrors,
            Percent = percent,
            Causes = causeList,
        };
    }

    /// <summary>Семейство без типоразмеров идёт в отчёт одной строкой (порт ExportLastReport: тип null).</summary>
    private static IEnumerable<FmTypeSize?> EnumerateTypes(FmFamilyEntry family)
    {
        return family.Types.Count > 0 ? family.Types : new FmTypeSize?[] { null };
    }
}
