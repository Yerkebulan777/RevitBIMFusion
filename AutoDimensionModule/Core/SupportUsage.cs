using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using GeometryUtils;

namespace AutoDimensionModule.Core;

internal sealed class SupportUsage
{
    private readonly Dictionary<long, List<XYZ>> _directions = [];

    internal void Add(DimLine line)
    {
        var seen = new HashSet<long>();
        for (int i = 0; i < line.ReferenceFaces.Count; i++)
        {
            long host = line.ReferenceFaces[i].HostId;
            if (!seen.Add(host))
            {
                continue;
            }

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
        var seen = new HashSet<long>();
        for (int i = 0; i < line.ReferenceFaces.Count; i++)
        {
            long host = line.ReferenceFaces[i].HostId;
            if (!seen.Add(host))
            {
                continue;
            }

            if (_directions.TryGetValue(host, out List<XYZ>? directions))
            {
                directions.Remove(line.Direction);
                if (directions.Count == 0)
                {
                    _directions.Remove(host);
                }
            }
        }
    }

    internal (double Value, string Details) MeasureSharedSupports(DimLine left, DimLine right)
    {
        var leftHosts = new HashSet<long>();
        for (int i = 0; i < left.ReferenceFaces.Count; i++)
        {
            leftHosts.Add(left.ReferenceFaces[i].HostId);
        }

        var shared = new SortedSet<long>();
        for (int i = 0; i < right.ReferenceFaces.Count; i++)
        {
            long host = right.ReferenceFaces[i].HostId;
            if (leftHosts.Contains(host))
            {
                shared.Add(host);
            }
        }
        long evidence = 0;
        var supports = new List<string>();
        foreach (long host in shared)
        {
            if (!_directions.TryGetValue(host, out List<XYZ>? directions))
            {
                continue;
            }

            int count = directions.Count(direction => VectorHelper.IsParallel(direction, left.Direction)
                && VectorHelper.IsParallel(direction, right.Direction));
            if (count < 2)
            {
                continue;
            }

            evidence += count - 1;
            supports.Add(host + ":" + count);
        }

        double share = evidence == 0 ? -1 : 2 * (evidence / (evidence + 1.0)) - 1;
        string details = "supports=[" + string.Join(",", supports) + "] evidence=" + evidence;
        return (share, details);
    }
}
