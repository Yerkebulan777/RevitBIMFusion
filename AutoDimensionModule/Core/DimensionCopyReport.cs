namespace AutoDimensionModule.Core;

/// <summary>Причина пропуска или ошибки для итогового отчёта; Level — уровень целевого вида.</summary>
internal sealed record ReportReason(string Level, bool IsError, string Text);

/// <summary>Сборка текста итогового окна: по уровням, уникальные причины с числом случаев.</summary>
internal static class DimensionCopyReport
{
    internal static void AddCreated(Dictionary<string, int> createdByLevel, string level, int count)
        => createdByLevel[level] = (createdByLevel.TryGetValue(level, out int current) ? current : 0) + count;

    /// <summary>
    /// По уровню: уникальные причины с числом случаев, ошибки первыми, затем частые.
    /// Виды одного уровня (как и недоступные виды с именем «?») объединяются в один блок.
    /// </summary>
    internal static IEnumerable<string> ByLevel(IReadOnlyDictionary<string, int> createdByLevel, IReadOnlyCollection<ReportReason> reasons)
    {
        foreach (KeyValuePair<string, int> level in createdByLevel)
        {
            yield return $"Уровень: {level.Key}  {level.Value} (создано)";
            foreach (var group in reasons
                         .Where(reason => reason.Level == level.Key)
                         .GroupBy(static reason => (reason.IsError, reason.Text))
                         .OrderByDescending(static group => group.Key.IsError)
                         .ThenByDescending(static group => group.Count()))
            {
                yield return $"      {group.Count()} ({(group.Key.IsError ? "ошибка" : "пропуск")}) - {group.Key.Text}";
            }

            yield return string.Empty;
        }
    }
}
