using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using GeometryUtils;

namespace AutoDimensionModule.Core;

// Индекс живых линий по элементам подтверждённых опор; несколько граней элемента дают одну запись линии.
internal sealed class SupportUsage
{
    private readonly Dictionary<long, List<XYZ>> _directions = [];

    internal void Add(DimLine line)
    {
        foreach (long host in line.ReferenceFaces.Select(static face => face.HostId).Distinct())
        {
            if (!_directions.TryGetValue(host, out List<XYZ>? directions))
            {
                directions = [];
                _directions.Add(host, directions);
            }

            directions.Add(line.Direction);
        }
    }

    internal void Remove(DimLine line)
    {
        foreach (long host in line.ReferenceFaces.Select(static face => face.HostId).Distinct())
        {
            List<XYZ> directions = _directions[host];
            directions.Remove(line.Direction);
            if (directions.Count == 0)
            {
                _directions.Remove(host);
            }
        }
    }

    internal (double Value, string Details) Shared(DimLine left, DimLine right)
    {
        IEnumerable<long> shared = left.ReferenceFaces.Select(static face => face.HostId)
            .Intersect(right.ReferenceFaces.Select(static face => face.HostId)).OrderBy(static id => id);
        long evidence = 0;
        var supports = new List<string>();
        foreach (long host in shared)
        {
            if (!_directions.TryGetValue(host, out List<XYZ>? directions))
            {
                continue;
            }

            // Допуск параллельности не транзитивен: проверяем обе линии, чтобы перестановка родителей не меняла счёт.
            int count = directions.Count(direction => VectorHelper.IsParallel(direction, left.Direction)
                && VectorHelper.IsParallel(direction, right.Direction));
            if (count < 2)
            {
                continue;
            }

            evidence += count - 1;
            supports.Add(host + ":" + count);
        }

        double share = evidence / (evidence + 1.0);
        string details = "supports=[" + string.Join(",", supports) + "] evidence=" + evidence;
        return (share, details);
    }
}
