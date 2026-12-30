using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal sealed class DimLineSnapshots
{
    private const double ChangeMinMm = 3;
    private readonly List<PendingBatch> _batches = [];
    private readonly Dictionary<int, DimLine> _last = [];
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

    internal void Capture(string style, IReadOnlyList<DimLine>? rooms, IReadOnlyList<DimLine>? perimeter = null, bool debugEnabled = true)
    {
        if (debugEnabled)
        {
            _batches.Add(new PendingBatch(style, rooms?.ToArray(), perimeter?.ToArray()));
        }
    }

    internal IEnumerable<Batch> WritePendingSnapshots(TraceIds traceIds)
    {
        PendingBatch[] pending = _batches.ToArray();
        _batches.Clear();
        foreach (PendingBatch batch in pending)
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
                    string change = FormatChange(line, absorbed, traceIds);
                    entries.Add(new Entry(line, change));
                    if (change.Length > 0)
                    {
                        _last[line.TraceId] = line;
                    }
                }

                return ids;
            }
        }
    }

    private string FormatChange(DimLine line, HashSet<int> absorbed, TraceIds traceIds)
    {
        if (!_last.TryGetValue(line.TraceId, out DimLine? previous))
        {
            if (!traceIds.TryGetParents(line.TraceId, out _))
            {
                return " + " + FormatLineFacts(line);
            }

            var sources = new SortedSet<int>();
            CollectSources(line.TraceId, sources, traceIds);
            absorbed.UnionWith(sources);
            return " " + string.Join("+", sources.Select(static id => "#" + id)) + "→ " + FormatLineFacts(line);
        }

        string delta = FormatGeometryChanges(previous, line);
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

    private static string FormatDuplicatePartners(DimLine line)
        => line.DuplicateWith.Count == 0
            ? string.Empty
            : " " + string.Join(",", line.DuplicateWith.Select(static id => "#" + id));

    internal static string FormatRoomIds(DimLine line)
        => line.Rooms.Count == 0
            ? string.Empty
            : string.Join(",", line.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id)));

    internal static string FormatLineFacts(DimLine line)
    {
        string length = UnitManager.FootToWholeMm(line.Length).ToString("0") + " mm";
        string text = line.Weight + " " + length;
        if (line.OffsetWhy.Length > 0)
        {
            text += " " + line.OffsetWhy;
        }

        string rooms = FormatRoomIds(line);
        if (rooms.Length > 0)
        {
            text += " room=" + rooms;
            if (line.HostId > 0)
            {
                text += " host=" + line.HostId;
            }
        }

        HashSet<long> boundary = line.BoundaryRawIds;
        long[] extraWitnesses = [.. line.DimensionElementIds.Where(id => !boundary.Contains(id))];
        if (extraWitnesses.Length > 0)
        {
            text += " witnesses+=" + string.Join(",", extraWitnesses);
        }

        if (line.DuplicateFaces > 0)
        {
            text += " dup=" + line.DuplicateFaces + FormatDuplicatePartners(line);
        }

        if (line.Score is DimLineScore score)
        {
            text += " score=" + score.ToCompactString();
        }

        if (line.Oppose is { Length: > 0 } oppose)
        {
            text += " oppose=" + oppose;
        }

        string ids = DimLineLogText.FormatBoundaryIds(line);
        if (ids.Length > 0)
        {
            text += " " + ids;
        }

        return text;
    }

    private static string FormatGeometryChanges(DimLine previous, DimLine line)
    {
        var parts = new List<string>();
        double perpMm = UnitManager.FootToWholeMm(line.ProjectInto(previous).PerpOffset - previous.PerpOffset);
        if (Math.Abs(perpMm) >= ChangeMinMm)
        {
            parts.Add("Δperp=" + perpMm.ToString("+0;-0") + " mm");
        }

        if (line.OffsetWhy.Length > 0 && previous.OffsetWhy != line.OffsetWhy)
        {
            parts.Add(line.OffsetWhy);
        }

        double minMm = UnitManager.FootToWholeMm(line.AlongMin - previous.AlongMin);
        double maxMm = UnitManager.FootToWholeMm(line.AlongMax - previous.AlongMax);
        if (Math.Abs(minMm) >= ChangeMinMm || Math.Abs(maxMm) >= ChangeMinMm)
        {
            parts.Add("Δalong=" + minMm.ToString("+0;-0") + "/" + maxMm.ToString("+0;-0") + " mm");
        }

        if (previous.Weight != line.Weight)
        {
            parts.Add(previous.Weight + "→" + line.Weight);
        }

        if (previous.DuplicateFaces != line.DuplicateFaces)
        {
            parts.Add("dup=" + line.DuplicateFaces + FormatDuplicatePartners(line));
        }

        if (previous.Oppose != line.Oppose && line.Oppose is { Length: > 0 } opp)
        {
            parts.Add("oppose=" + opp);
        }

        if (!previous.ShiftNormal.IsAlmostEqualTo(line.ShiftNormal))
        {
            parts.Add("Δnormal");
        }

        string ids = DimLineLogText.FormatBoundaryIdChanges(previous, line);
        if (ids.Length > 0)
        {
            parts.Add(ids);
        }

        return string.Join(" ", parts);
    }
}
