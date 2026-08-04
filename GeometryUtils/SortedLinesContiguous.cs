namespace GeometryUtils;

/// <summary>
/// Упорядочивает осевые участки в непрерывную цепочку: попарно сопоставляет ближайшие торцы
/// (сортировка пар по расстоянию, каждый торец — не более одной связи), затем обходит граф связей.
/// </summary>
public static class SortedLinesContiguous
{
    /// <summary>
    /// Строит цепочку участков с корректной ориентацией (разворот при необходимости).
    /// </summary>
    /// <param name="segments">Участки в произвольном порядке.</param>
    /// <param name="getStart">Начало участка в направлении обхода по умолчанию.</param>
    /// <param name="getEnd">Конец участка в направлении обхода по умолчанию.</param>
    /// <param name="reverse">Разворот участка (swap start/end).</param>
    public static List<T> Order<T>(
        IReadOnlyList<T> segments,
        Func<T, TopologyPoint> getStart,
        Func<T, TopologyPoint> getEnd,
        Func<T, T> reverse)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (getStart is null)
        {
            throw new ArgumentNullException(nameof(getStart));
        }

        if (getEnd is null)
        {
            throw new ArgumentNullException(nameof(getEnd));
        }

        if (reverse is null)
        {
            throw new ArgumentNullException(nameof(reverse));
        }

        int count = segments.Count;

        if (count == 0)
        {
            return [];
        }

        if (count == 1)
        {
            return [segments[0]];
        }

        var links = new int[count * 2];
        for (int index = 0; index < links.Length; index++)
        {
            links[index] = -1;
        }

        MatchNearestEndpoints(segments, getStart, getEnd, links);

        var visited = new bool[count];
        var chain = new List<T>(count);

        while (chain.Count < count)
        {
            int startIndex = FindNextUnvisited(count, visited);

            if (startIndex < 0)
            {
                break;
            }

            AppendComponentWalk(startIndex, segments, getStart, getEnd, reverse, links, visited, chain);
        }

        return chain;
    }

    private static void MatchNearestEndpoints<T>(
        IReadOnlyList<T> segments,
        Func<T, TopologyPoint> getStart,
        Func<T, TopologyPoint> getEnd,
        int[] links)
    {
        int count = segments.Count;
        var candidates = new List<EndpointPair>(count * count * 4);

        for (int leftIndex = 0; leftIndex < count; leftIndex++)
        {
            TopologyPoint leftStart = getStart(segments[leftIndex]);
            TopologyPoint leftEnd = getEnd(segments[leftIndex]);

            for (int rightIndex = leftIndex + 1; rightIndex < count; rightIndex++)
            {
                TopologyPoint rightStart = getStart(segments[rightIndex]);
                TopologyPoint rightEnd = getEnd(segments[rightIndex]);

                AddCandidate(candidates, leftIndex, leftAtStart: true, leftStart, rightIndex, rightAtStart: true, rightStart);
                AddCandidate(candidates, leftIndex, leftAtStart: true, leftStart, rightIndex, rightAtStart: false, rightEnd);
                AddCandidate(candidates, leftIndex, leftAtStart: false, leftEnd, rightIndex, rightAtStart: true, rightStart);
                AddCandidate(candidates, leftIndex, leftAtStart: false, leftEnd, rightIndex, rightAtStart: false, rightEnd);
            }
        }

        candidates.Sort(static (left, right) => left.Distance.CompareTo(right.Distance));

        var used = new bool[count * 2];

        foreach (EndpointPair candidate in candidates)
        {
            if (used[candidate.LeftEndpoint] || used[candidate.RightEndpoint])
            {
                continue;
            }

            used[candidate.LeftEndpoint] = true;
            used[candidate.RightEndpoint] = true;
            links[candidate.LeftEndpoint] = candidate.RightEndpoint;
            links[candidate.RightEndpoint] = candidate.LeftEndpoint;
        }
    }

    private static void AddCandidate(
        List<EndpointPair> candidates,
        int leftIndex,
        bool leftAtStart,
        TopologyPoint leftPoint,
        int rightIndex,
        bool rightAtStart,
        TopologyPoint rightPoint)
    {
        int leftEndpoint = ToEndpointId(leftIndex, leftAtStart);
        int rightEndpoint = ToEndpointId(rightIndex, rightAtStart);
        double distance = leftPoint.DistanceTo(rightPoint);
        candidates.Add(new EndpointPair(leftEndpoint, rightEndpoint, distance));
    }

    private static void AppendComponentWalk<T>(
        int startIndex,
        IReadOnlyList<T> segments,
        Func<T, TopologyPoint> getStart,
        Func<T, TopologyPoint> getEnd,
        Func<T, T> reverse,
        int[] links,
        bool[] visited,
        List<T> chain)
    {
        bool startReversed = ShouldStartReversed(startIndex, links);
        T oriented = startReversed ? reverse(segments[startIndex]) : segments[startIndex];
        chain.Add(oriented);
        visited[startIndex] = true;

        int tipEndpoint = startReversed ? ToEndpointId(startIndex, isStart: true) : ToEndpointId(startIndex, isStart: false);

        while (links[tipEndpoint] >= 0)
        {
            int partnerEndpoint = links[tipEndpoint];
            int partnerIndex = partnerEndpoint / 2;

            if (visited[partnerIndex])
            {
                break;
            }

            bool partnerAtStart = partnerEndpoint % 2 == 0;
            bool partnerReversed = !partnerAtStart;
            T partnerOriented = partnerReversed ? reverse(segments[partnerIndex]) : segments[partnerIndex];
            chain.Add(partnerOriented);
            visited[partnerIndex] = true;

            tipEndpoint = partnerReversed
                ? ToEndpointId(partnerIndex, isStart: true)
                : ToEndpointId(partnerIndex, isStart: false);
        }
    }

    private static bool ShouldStartReversed(int segmentIndex, int[] links)
    {
        int startEndpoint = ToEndpointId(segmentIndex, isStart: true);
        int endEndpoint = ToEndpointId(segmentIndex, isStart: false);
        bool startLinked = links[startEndpoint] >= 0;
        bool endLinked = links[endEndpoint] >= 0;

        if (endLinked)
        {
            return false;
        }

        if (startLinked)
        {
            return true;
        }

        return false;
    }

    private static int FindNextUnvisited(int count, bool[] visited)
    {
        for (int index = 0; index < count; index++)
        {
            if (!visited[index])
            {
                return index;
            }
        }

        return -1;
    }

    private static int ToEndpointId(int segmentIndex, bool isStart) => (segmentIndex * 2) + (isStart ? 0 : 1);

    private readonly record struct EndpointPair(int LeftEndpoint, int RightEndpoint, double Distance);
}
