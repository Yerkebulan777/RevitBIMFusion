using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Пакет фасада до PerimeterFacadeMaxWythes слоёв (обшивка/утеплитель + конструкция).
// BFS по касанию капсул от кожи flood. Колонны в pack не расширяют. Чистая геометрия — net8-тесты.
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

        foreach (long exposedId in exposedIds)
        {
            depth[exposedId] = 1;
            if (IsColumnOnly(exposedId, capsules))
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

            foreach (Capsule candidate in capsules)
            {
                if (candidate.Length <= ParallelEpsilon
                    || candidate.IsColumn
                    || pack.Contains(candidate.Id))
                {
                    continue;
                }

                if (!TouchesSeed(candidate, capsules, seedId, cellSize))
                {
                    continue;
                }

                if (!pack.Add(candidate.Id))
                {
                    continue;
                }

                depth[candidate.Id] = depth[seedId] + 1;
                added.Add((candidate.Id, seedId));
                queue.Enqueue(candidate.Id);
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

    private static bool IsColumnOnly(long id, IReadOnlyList<Capsule> capsules)
    {
        bool any = false;

        foreach (Capsule capsule in capsules)
        {
            if (capsule.Id != id)
            {
                continue;
            }

            any = true;
            if (!capsule.IsColumn)
            {
                return false;
            }
        }

        return any;
    }

    private static bool TouchesSeed(
        Capsule candidate,
        IReadOnlyList<Capsule> capsules,
        long seedId,
        double cellSize)
    {
        foreach (Capsule seed in capsules)
        {
            if (seed.Id == seedId && Touches(candidate, seed, cellSize))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Touches(Capsule candidate, Capsule seed, double cellSize)
    {
        double sinZ = Math.Abs(candidate.Direction.CrossProduct(seed.Direction).Z);
        if (seed.Length <= ParallelEpsilon || sinZ >= SegmentMergePredicate.AlmostEqualTolerance)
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
