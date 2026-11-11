using AutoDimensionModule.Models;
using AutoDimensionModule.Services;

namespace AutoDimensionModule.Core;

// Дубль грани и дубль сегмента (GLOSSARY): правило склейки 11, ledger 13 и счётчика D; геометрический отбор 10 — DuplicateLineFilter.
internal static class FaceDuplicates
{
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
            int match = FindMatch(a, k, b);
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

    // Элемент и вес грани (Grid = Auxiliary): по ним решается, может ли пара граней быть дублем.
    internal readonly record struct Owner(long HostId, BoundaryWeight Weight);

    // Грань с позицией вдоль общей оси, мм.
    internal readonly record struct Placed(double Mm, Owner Owner);

    // Дубль — грани одного элемента или обе Auxiliary; грани разных элементов с другим весом не дубль.
    // Неизвестный владелец (default) может быть дублем любой грани: так считаются линии без данных о гранях.
    internal static bool CanPair(Owner first, Owner second) => first == default || second == default
        || first.HostId == second.HostId
        || (first.Weight == BoundaryWeight.Auxiliary && second.Weight == BoundaryWeight.Auxiliary);

    private static bool CanPair(WitnessFact first, WitnessFact second) => CanPair(OwnerOf(first), OwnerOf(second));

    private static bool CanPair(Placed first, Placed second) => CanPair(first.Owner, second.Owner);

    private static Owner OwnerOf(WitnessFact witness) => new(witness.HostId, witness.EffectiveWeight);

    internal static int FindMatch(IReadOnlyList<WitnessFact> chain, int face, IReadOnlyList<WitnessFact> other)
        => FindMatch(chain, face, other, static witness => witness.AlongMm, CanPair);

    // Ближайшая к anchor грань, которая может быть его дублем, строго ближе FaceMatchMm вдоль; -1, если такой нет.
    // canPair симметричен, поэтому порядок аргументов не важен.
    private static int FindNearest<T>(IReadOnlyList<T> faces, Func<T, double> alongMm, T anchor, Func<T, T, bool> canPair)
    {
        double atMm = alongMm(anchor);
        int found = -1;
        double nearest = DimensionThresholds.FaceMatchMm - 1e-9;
        for (int k = 0; k < faces.Count; k++)
        {
            double distance = Math.Abs(alongMm(faces[k]) - atMm);
            if (distance < nearest && canPair(anchor, faces[k]))
            {
                found = k;
                nearest = distance;
            }
        }

        return found;
    }

    // Пара один к одному: грань соседа ближайшая к этой грани, и для неё ближайшая в цепочке — эта же грань.
    private static int FindMatch<T>(IReadOnlyList<T> chain, int face, IReadOnlyList<T> other, Func<T, double> alongMm, Func<T, T, bool> canPair)
    {
        int index = FindNearest(other, alongMm, chain[face], canPair);
        return index >= 0 && FindNearest(chain, alongMm, other[index], canPair) == face ? index : -1;
    }

    // Позиции вдоль общей оси, отсортированы. Сегмент — соседние грани одной линии, оба конца которых — дубли соседних граней другой.
    internal static (int Faces, int Segments) Count(IReadOnlyList<WitnessFact> left, IReadOnlyList<WitnessFact> right)
        => Count(left, right, static witness => witness.AlongMm, CanPair);

    internal static (int Faces, int Segments) Count(IReadOnlyList<Placed> left, IReadOnlyList<Placed> right)
        => Count(left, right, static face => face.Mm, CanPair);

    private static (int Faces, int Segments) Count<T>(IReadOnlyList<T> left, IReadOnlyList<T> right, Func<T, double> alongMm, Func<T, T, bool> canPair)
    {
        int faces = 0;
        int segments = 0;
        int previous = -1;
        for (int k = 0; k < left.Count; k++)
        {
            int match = FindMatch(left, k, right, alongMm, canPair);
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
    internal static double Share(IReadOnlyList<Placed> left, IReadOnlyList<Placed> right)
    {
        int fewer = Math.Min(left.Count, right.Count);
        if (fewer == 0)
        {
            return 0;
        }

        (int faces, int segments) = Count(left, right);
        return (double)(faces + segments) / (2 * fewer - 1);
    }
}
