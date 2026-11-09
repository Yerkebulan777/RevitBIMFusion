using AutoDimensionModule.Services;

namespace AutoDimensionModule.Core;

// Дубль грани и дубль сегмента (GLOSSARY): одно правило для склейки 11 и ledger 13.
internal static class FaceDuplicates
{
    internal const double AlongMm = 30;

    internal readonly record struct Duplicate(bool Horizontal, int Left, int Right, string LeftSegment, string RightSegment);

    internal static bool HasNewSegments(IReadOnlyList<ChainFact> baseline, IReadOnlyList<ChainFact> candidate, TraceIds? traceIds = null)
        => HasNewSegments(Collect(baseline), Collect(candidate), traceIds);

    internal static bool HasNewSegments(IReadOnlyList<Duplicate> baseline, IReadOnlyList<Duplicate> candidate, TraceIds? traceIds = null)
    {
        int[] assigned = Enumerable.Repeat(-1, baseline.Count).ToArray();
        for (int i = 0; i < candidate.Count; i++)
        {
            if (!Match(i, new bool[baseline.Count]))
            {
                return true;
            }
        }
        return false;

        bool Match(int index, bool[] seen)
        {
            Duplicate current = candidate[index];
            for (int j = 0; j < baseline.Count; j++)
            {
                Duplicate old = baseline[j];
                if (seen[j] || current.Horizontal != old.Horizontal || !SameOwnersAndSegments(current, old))
                {
                    continue;
                }
                seen[j] = true;
                if (assigned[j] < 0 || Match(assigned[j], seen))
                {
                    assigned[j] = index;
                    return true;
                }
            }
            return false;
        }

        bool SameOwnersAndSegments(Duplicate current, Duplicate old) =>
            current.LeftSegment == old.LeftSegment && current.RightSegment == old.RightSegment
                && Descends(current.Left, old.Left) && Descends(current.Right, old.Right)
            || current.LeftSegment == old.RightSegment && current.RightSegment == old.LeftSegment
                && Descends(current.Left, old.Right) && Descends(current.Right, old.Left);

        bool Descends(int child, int parent) => child == parent
            || traceIds is not null && traceIds.TryGetParents(child, out int[] parents) && parents.Any(id => Descends(id, parent));
    }

    internal static List<Duplicate> Collect(IReadOnlyList<ChainFact> chains)
    {
        var result = new List<Duplicate>();
        for (int i = 0; i < chains.Count; i++)
        {
            for (int j = i + 1; j < chains.Count; j++)
            {
                result.AddRange(Collect(chains[i], chains[j]));
            }
        }
        return result;
    }

    internal static Duplicate[] Collect(ChainFact left, ChainFact right)
    {
        if (!DimensionAnalysis.AreNeighboringChains(left, right))
        {
            return [];
        }
        var result = new List<Duplicate>();
        WitnessFact[] a = [.. left.Witnesses.OrderBy(static w => w.AlongMm)];
        WitnessFact[] b = [.. right.Witnesses.OrderBy(static w => w.AlongMm)];
        int previous = -1;
        for (int k = 0; k < a.Length; k++)
        {
            int match = FindMatch(a, k, b, static w => w.AlongMm);
            if (match >= 0 && previous >= 0 && Math.Abs(match - previous) == 1)
            {
                string first = Segment(a[k - 1], a[k]);
                string second = Segment(b[previous], b[match]);
                result.Add(new Duplicate(Math.Abs(left.Dx) >= Math.Abs(left.Dy), left.TraceId, right.TraceId, first, second));
            }
            previous = match;
        }
        return [.. result];

        static string Segment(WitnessFact a, WitnessFact b)
        {
            string first = a.HostId + "@" + Math.Round(a.AlongMm);
            string second = b.HostId + "@" + Math.Round(b.AlongMm);
            return string.CompareOrdinal(first, second) <= 0 ? first + "/" + second : second + "/" + first;
        }
    }

    // Ближайшая грань строго ближе AlongMm вдоль; -1, если такой нет.
    internal static int FindNearest<T>(IReadOnlyList<T> faces, Func<T, double> alongMm, double atMm)
    {
        int found = -1;
        double nearest = AlongMm;
        for (int k = 0; k < faces.Count; k++)
        {
            double distance = Math.Abs(alongMm(faces[k]) - atMm);
            if (distance < nearest)
            {
                found = k;
                nearest = distance;
            }
        }

        return found;
    }

    // Пара один к одному: грань соседа ближайшая к этой грани, и для неё ближайшая в цепочке — эта же грань.
    internal static int FindMatch<T>(IReadOnlyList<T> chain, int face, IReadOnlyList<T> other, Func<T, double> alongMm)
    {
        int index = FindNearest(other, alongMm, alongMm(chain[face]));
        return index >= 0 && FindNearest(chain, alongMm, alongMm(other[index])) == face ? index : -1;
    }

    // Keys within one line must be unique (non-empty duplicates after the first are ignored).
    // Faces of two lines that are one face: the same key first, then (when positions are known) one to one closer than AlongMm along the axis.
    internal static IEnumerable<(int First, int Second)> MatchFaces(
        string[] firstKeys, double[] firstMm, string[] secondKeys, double[] secondMm)
    {
        if ((firstMm.Length != 0 && firstMm.Length != firstKeys.Length) || (secondMm.Length != 0 && secondMm.Length != secondKeys.Length))
        {
            throw new ArgumentException("Positions must be empty or have one per face.");
        }

        int[] match = [.. Enumerable.Repeat(-1, firstKeys.Length)];
        for (int k = 0; k < firstKeys.Length; k++)
        {
            if (IsFirstOccurrence(firstKeys, k))
            {
                match[k] = Array.IndexOf(secondKeys, firstKeys[k]);
            }
        }

        if (firstMm.Length != 0 && secondMm.Length != 0)
        {
            // Only faces left after the exact-key matches compete by position.
            int[] free = [.. Enumerable.Range(0, firstKeys.Length).Where(k => match[k] < 0 && IsFirstOccurrence(firstKeys, k))];
            int[] available = [.. Enumerable.Range(0, secondKeys.Length).Where(m => secondKeys[m].Length > 0 && !match.Contains(m))];
            double[] freeMm = [.. free.Select(k => firstMm[k])];
            double[] availableMm = [.. available.Select(m => secondMm[m])];
            for (int f = 0; f < free.Length; f++)
            {
                int near = FindMatch(freeMm, f, availableMm, static along => along);
                if (near >= 0)
                {
                    match[free[f]] = available[near];
                }
            }
        }

        for (int k = 0; k < match.Length; k++)
        {
            if (match[k] >= 0)
            {
                yield return (k, match[k]);
            }
        }
    }

    private static bool IsFirstOccurrence(string[] keys, int index)
        => keys[index].Length > 0 && Array.IndexOf(keys, keys[index]) == index;

    // Позиции вдоль общей оси, отсортированы. Сегмент — соседние грани одной линии, оба конца которых — дубли соседних граней другой.
    internal static (int Faces, int Segments) Count(IReadOnlyList<double> leftMm, IReadOnlyList<double> rightMm)
    {
        int faces = 0;
        int segments = 0;
        int previous = -1;
        for (int k = 0; k < leftMm.Count; k++)
        {
            int match = FindMatch(leftMm, k, rightMm, static along => along);
            if (match < 0)
            {
                previous = -1;
                continue;
            }

            faces++;
            if (previous >= 0 && Math.Abs(match - previous) == 1)
            {
                segments++;
            }

            previous = match;
        }

        return (faces, segments);
    }

    // Доля дублей граней и сегментов от меньшей линии: 1 — меньшая линия целиком повторяет соседа.
    internal static double Share(IReadOnlyList<double> leftMm, IReadOnlyList<double> rightMm)
    {
        int fewer = Math.Min(leftMm.Count, rightMm.Count);
        if (fewer == 0)
        {
            return 0;
        }

        (int faces, int segments) = Count(leftMm, rightMm);
        return (double)(faces + segments) / (2 * fewer - 1);
    }
}
