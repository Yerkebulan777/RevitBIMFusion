using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// До PerimeterFacadeMaxWythes слоёв от кожи flood. Колонны пакет не расширяют.
internal static class PerimeterFacadePack
{
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct Capsule(
        long Id,
        XYZ Start,
        XYZ Direction,
        double Length,
        double HalfWidth,
        bool IsColumn = false);

    internal static IReadOnlyList<(long Id, long ExposedId)> CollectTouching(
        IReadOnlyList<Capsule> capsules,
        HashSet<long> exposedIds,
        double cellSize)
    {
        var added = new List<(long Id, long ExposedId)>();
        var pack = new HashSet<long>(exposedIds);
        var depth = new Dictionary<long, int>(exposedIds.Count);
        var queue = new Queue<long>(exposedIds.Count);
        ILookup<long, Capsule> byId = capsules.ToLookup(static capsule => capsule.Id);

        foreach (long exposedId in exposedIds)
        {
            depth[exposedId] = 1;
            if (IsColumnOnly(byId[exposedId]) || IsBearing(byId[exposedId]))
            {
                continue;
            }

            queue.Enqueue(exposedId);
        }

        while (queue.Count > 0)
        {
            long seedId = queue.Dequeue();
            if (depth[seedId] >= DimensionThresholds.PerimeterFacadeMaxWythes)
            {
                continue;
            }

            IEnumerable<Capsule> seeds = byId[seedId];
            foreach (Capsule candidate in capsules)
            {
                if (candidate.Length <= ParallelEpsilon
                    || candidate.IsColumn
                    || pack.Contains(candidate.Id)
                    || !seeds.Any(seed => Touches(candidate, seed, cellSize)))
                {
                    continue;
                }

                _ = pack.Add(candidate.Id);
                depth[candidate.Id] = depth[seedId] + 1;
                added.Add((candidate.Id, seedId));
                if (!IsBearing(byId[candidate.Id]))
                {
                    queue.Enqueue(candidate.Id);
                }
            }
        }

        return added;
    }

    // Участки оси кандидата, перекрытые стенами пакета (не колоннами) — вместо полной оси
    // при пустых flood-интервалах.
    internal static IReadOnlyList<(double From, double To)> CoveredAlong(
        Capsule candidate,
        IReadOnlyList<Capsule> capsules,
        HashSet<long> packIds,
        double cellSize)
    {
        var spans = new List<(double From, double To)>();

        if (candidate.Length <= ParallelEpsilon)
        {
            return spans;
        }

        foreach (Capsule seed in capsules)
        {
            if (seed.Id == candidate.Id
                || seed.IsColumn
                || !packIds.Contains(seed.Id)
                || !Touches(candidate, seed, cellSize))
            {
                continue;
            }

            XYZ seedEnd = seed.Start + (seed.Direction * seed.Length);
            XYZ fromCandidate = seed.Start - candidate.Start;
            XYZ fromCandidateEnd = seedEnd - candidate.Start;
            double alongStart = fromCandidate.DotProduct(candidate.Direction);
            double alongEnd = fromCandidateEnd.DotProduct(candidate.Direction);
            double from = Math.Max(0, Math.Min(alongStart, alongEnd));
            double to = Math.Min(candidate.Length, Math.Max(alongStart, alongEnd));
            if (to - from > ParallelEpsilon)
            {
                spans.Add((from, to));
            }
        }

        spans.Sort((left, right) => left.From.CompareTo(right.From));
        return MergeSpans(spans);
    }

    private static IReadOnlyList<(double From, double To)> MergeSpans(List<(double From, double To)> spans)
    {
        if (spans.Count == 0)
        {
            return spans;
        }

        var merged = new List<(double From, double To)>(spans.Count);
        double from = spans[0].From;
        double to = spans[0].To;

        for (int index = 1; index < spans.Count; index++)
        {
            if (spans[index].From <= to + ParallelEpsilon)
            {
                to = Math.Max(to, spans[index].To);
                continue;
            }

            merged.Add((from, to));
            from = spans[index].From;
            to = spans[index].To;
        }

        merged.Add((from, to));
        return merged;
    }

    // Толстая стена пакет вглубь не распространяет: за ней — внутренние стены.
    // parts — все капсулы одного элемента.
    private static bool IsBearing(IEnumerable<Capsule> parts)
        => parts.Any(static capsule => !capsule.IsColumn && DimensionThresholds.IsBearingWallWidth(capsule.HalfWidth * 2));

    private static bool IsColumnOnly(IEnumerable<Capsule> parts)
    {
        bool any = false;
        foreach (Capsule capsule in parts)
        {
            if (!capsule.IsColumn)
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    private static bool Touches(Capsule candidate, Capsule seed, double cellSize)
    {
        if (seed.Length <= ParallelEpsilon || !VectorHelper.IsParallel(candidate.Direction, seed.Direction))
        {
            return false;
        }

        XYZ candidateEnd = candidate.Start + (candidate.Direction * candidate.Length);
        XYZ deltaStart = candidate.Start - seed.Start;
        XYZ deltaEnd = candidateEnd - seed.Start;
        double startGap = Math.Abs(deltaStart.CrossProduct(seed.Direction).Z);
        double endGap = Math.Abs(deltaEnd.CrossProduct(seed.Direction).Z);
        double perp = Math.Max(startGap, endGap);
        double candidateHalf = Math.Max(candidate.HalfWidth, cellSize);
        double seedHalf = Math.Max(seed.HalfWidth, cellSize);

        if (perp > candidateHalf + seedHalf + cellSize + ParallelEpsilon)
        {
            return false;
        }

        double alongStart = deltaStart.DotProduct(seed.Direction);
        double alongEnd = deltaEnd.DotProduct(seed.Direction);
        return SegmentMergePredicate.AlongConnected(
            0,
            seed.Length,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            cellSize);
    }
}
