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
                string status = FmEntryStatus.GetTypeStatus(family, type);
                bool ignored = FmEntryStatus.IsIgnored(status);
                bool ok = FmEntryStatus.IsOk(status);
                if (!ignored)
                {
                    allIgnored = false;
                }

                if (!ok && !ignored)
                {
                    hasError = true;
                    AddCause(causes, status, familyCauses, type is not null, family.IsTypeSize);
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

    private static void AddCause(Dictionary<string, (int Families, int TypeSizes)> causes, string status, ISet<string> familyCauses, bool hasType, bool isTypeSizeFamily)
    {
        // Причины: текст статуса режется по ';', каждая непустая часть — отдельная причина.
        string[] parts = status.Split(';');
        foreach (string part in parts)
        {
            string reason = part.Trim();
            if (reason.Length == 0 || !familyCauses.Add(reason))
            {
                continue;
            }

            (int Families, int TypeSizes) count = causes.TryGetValue(reason, out var existing) ? existing : (0, 0);
            if (isTypeSizeFamily)
            {
                count.TypeSizes += hasType ? 1 : 0;
            }
            else
            {
                count.Families += 1;
            }

            causes[reason] = count;
        }
    }
}
