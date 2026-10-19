using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// История сравнения снимков не зависит от видимости и отрисованных ElementId.
internal sealed class DimLineSnapshots
{
    // Сдвиг или растяжение линии, мм, с которого линия считается изменённой. Не настраивается в Settings.
    private const double ChangeMinMm = 3;
    private readonly List<PendingBatch> _batches = [];
    private readonly Dictionary<int, DimLine> _last = [];
    // null в снимке сохраняет прошлый набор вида; пустой набор снимает все его линии.
    private readonly HashSet<int>[] _previousIds = [[], []];

    private readonly record struct PendingBatch(string Style, DimLine[]? Rooms, DimLine[]? Perimeter);
    internal readonly record struct Entry(DimLine Line, string Change);
    internal readonly record struct Batch(string Style, Entry[] Lines, int[] Dropped);

    internal void Reset()
    {
        _batches.Clear();
        _last.Clear();
        _previousIds[0] = [];
        _previousIds[1] = [];
    }

    internal void Snap(string style, IReadOnlyList<DimLine>? rooms, IReadOnlyList<DimLine>? perimeter = null, bool debugEnabled = true)
    {
        // Этап без отладки не сдвигает базу сравнения; видимость слоя не участвует.
        if (debugEnabled)
        {
            _batches.Add(new PendingBatch(style, rooms?.ToArray(), perimeter?.ToArray()));
        }
    }

    internal IEnumerable<Batch> Drain(TraceIds traceIds)
    {
        foreach (PendingBatch batch in _batches)
        {
            var absorbed = new HashSet<int>();
            var entries = new List<Entry>();
            HashSet<int>?[] seen = [Visit(batch.Rooms), Visit(batch.Perimeter)];
            var dropped = new List<int>();
            for (int kind = 0; kind < seen.Length; kind++)
            {
                if (seen[kind] is not HashSet<int> ids)
                {
                    continue;
                }

                dropped.AddRange(_previousIds[kind].Where(id => !ids.Contains(id) && !absorbed.Contains(id)));
                _previousIds[kind] = ids;
            }

            yield return new Batch(batch.Style, entries.ToArray(), dropped.ToArray());

            HashSet<int>? Visit(DimLine[]? lines)
            {
                if (lines is null)
                {
                    return null;
                }

                var ids = new HashSet<int>();
                foreach (DimLine line in lines)
                {
                    if (line.TraceId == 0)
                    {
                        continue;
                    }

                    _ = ids.Add(line.TraceId);
                    string change = Change(line, absorbed, traceIds);
                    entries.Add(new Entry(line, change));
                    // Мелкий дрейф копится относительно последнего заметного изменения.
                    if (change.Length > 0)
                    {
                        _last[line.TraceId] = line;
                    }
                }

                return ids;
            }
        }

        _batches.Clear();
    }

    // Пусто — линия не изменилась. Склейка линий перечисляет исходные линии прошлых снимков, минуя промежуточные.
    private string Change(DimLine line, HashSet<int> absorbed, TraceIds traceIds)
    {
        if (!_last.TryGetValue(line.TraceId, out DimLine? previous))
        {
            if (!traceIds.TryGetParents(line.TraceId, out _))
            {
                return " + " + Facts(line);
            }

            var sources = new SortedSet<int>();
            CollectSources(line.TraceId, sources, traceIds);
            absorbed.UnionWith(sources);
            return " " + string.Join("+", sources.Select(static id => "#" + id)) + "→ " + Facts(line);
        }

        string delta = Delta(previous, line);
        return delta.Length == 0 ? string.Empty : " " + delta;
    }

    private void CollectSources(int id, ISet<int> sources, TraceIds traceIds)
    {
        if (_last.ContainsKey(id) || !traceIds.TryGetParents(id, out int[] parents))
        {
            _ = sources.Add(id);
            return;
        }

        foreach (int parent in parents)
        {
            CollectSources(parent, sources, traceIds);
        }
    }

    // Партнёры шага 12: " #12,#34".
    private static string DupWith(DimLine line)
        => line.DuplicateWith.Count == 0
            ? string.Empty
            : " " + string.Join(",", line.DuplicateWith.Select(static id => "#" + id));

    // Пусто — периметр. Несколько помещений — через запятую, как в строке склейки.
    internal static string Rooms(DimLine line)
        => line.Rooms.Count == 0
            ? string.Empty
            : string.Join(",", line.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id)));

    internal static string Facts(DimLine line)
    {
        string length = UnitManager.FootToWholeMm(line.Length).ToString("0") + "мм";
        string text = line.Weight + " " + length;
        string rooms = Rooms(line);
        if (rooms.Length > 0)
        {
            text += " room=" + rooms;
            if (line.HostId > 0)
            {
                text += " host=" + line.HostId;
            }
        }

        if (line.DimensionElementIds.Count > 0)
        {
            text += " witnesses=" + string.Join(",", line.DimensionElementIds);
        }

        if (line.DuplicateFaces > 0)
        {
            text += " dup=" + line.DuplicateFaces + DupWith(line);
        }

        if (line.Score is DimLineScore score)
        {
            text += " score=" + score;
        }

        if (line.Oppose is { Length: > 0 } oppose)
        {
            text += " oppose=" + oppose;
        }

        string ids = DimLineLogText.Ids(line);
        if (ids.Length > 0)
        {
            text += " " + ids;
        }

        return text;
    }

    private static string Delta(DimLine previous, DimLine line)
    {
        var parts = new List<string>();
        double perpMm = UnitManager.FootToWholeMm(line.PerpOffset - previous.PerpOffset);
        if (Math.Abs(perpMm) >= ChangeMinMm)
        {
            parts.Add("Δperp=" + perpMm.ToString("+0;-0") + "мм");
        }

        if (line.OffsetWhy.Length > 0 && previous.OffsetWhy != line.OffsetWhy)
        {
            parts.Add(line.OffsetWhy);
        }

        double minMm = UnitManager.FootToWholeMm(line.AlongMin - previous.AlongMin);
        double maxMm = UnitManager.FootToWholeMm(line.AlongMax - previous.AlongMax);
        if (Math.Abs(minMm) >= ChangeMinMm || Math.Abs(maxMm) >= ChangeMinMm)
        {
            parts.Add("Δalong=" + minMm.ToString("+0;-0") + "/" + maxMm.ToString("+0;-0") + "мм");
        }

        if (previous.Weight != line.Weight)
        {
            parts.Add(previous.Weight + "→" + line.Weight);
        }

        if (previous.DuplicateFaces != line.DuplicateFaces)
        {
            parts.Add("dup=" + line.DuplicateFaces + DupWith(line));
        }

        if (previous.Oppose != line.Oppose && line.Oppose is { Length: > 0 } opp)
        {
            parts.Add("oppose=" + opp);
        }

        if (!previous.ShiftNormal.IsAlmostEqualTo(line.ShiftNormal))
        {
            parts.Add("Δnormal");
        }

        string ids = DimLineLogText.IdDelta(previous, line);
        if (ids.Length > 0)
        {
            parts.Add(ids);
        }

        return string.Join(" ", parts);
    }
}
