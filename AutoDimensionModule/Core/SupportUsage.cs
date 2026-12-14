using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using GeometryUtils;

namespace AutoDimensionModule.Core;

internal sealed class SupportUsage
{
    private readonly Dictionary<long, List<XYZ>> _directions = [];

    private static IEnumerable<long> DistinctHosts(DimLine line)
        => line.ReferenceFaces.Select(static face => face.HostId).Distinct();

    internal void Add(DimLine line)
    {
        foreach (long host in DistinctHosts(line))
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
        foreach (long host in DistinctHosts(line))
        {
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

    internal (double Value, string Details) MeasureSharedSupports(DimLine left, DimLine right, bool includeDetails = true)
    {
        // Intersect already returns distinct hosts. Only the journal requires sorted output.
        IEnumerable<long> shared = left.ReferenceFaces.Select(static face => face.HostId)
            .Intersect(right.ReferenceFaces.Select(static face => face.HostId));
        if (includeDetails)
        {
            shared = shared.OrderBy(static id => id);
        }
        long evidence = 0;
        List<string>? supports = includeDetails ? [] : null;
        foreach (long host in shared)
        {
            if (!_directions.TryGetValue(host, out List<XYZ>? directions))
            {
                continue;
            }

            int count = 0;
            foreach (XYZ direction in directions)
            {
                if (VectorHelper.IsParallel(direction, left.Direction) && VectorHelper.IsParallel(direction, right.Direction))
                {
                    count++;
                }
            }

            if (count < 2)
            {
                continue;
            }

            evidence += count - 1;
            supports?.Add(host + ":" + count);
        }

        double share = evidence == 0 ? -1 : 2 * (evidence / (evidence + 1.0)) - 1;
        string details = supports is null ? string.Empty : "supports=[" + string.Join(",", supports) + "] evidence=" + evidence;
        return (share, details);
    }
}
