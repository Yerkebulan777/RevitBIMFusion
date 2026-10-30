using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

/// <summary>
/// Причина пропуска или ошибки для итогового отчёта; Level — уровень целевого вида. Line, SourceId и Detail —
/// для красной линии и строки лога: где был размер, чей он и что именно не сошлось.
/// </summary>
internal sealed record ReportReason(string Level, bool IsError, string Text, CopyLinePlan? Line = null, long SourceId = 0, string Detail = "");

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
        ILookup<string, ReportReason> byLevel = reasons.ToLookup(static reason => reason.Level);
        foreach (KeyValuePair<string, int> level in createdByLevel)
        {
            yield return $"Уровень: {level.Key}  {level.Value} (создано)";
            foreach (var group in byLevel[level.Key]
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
