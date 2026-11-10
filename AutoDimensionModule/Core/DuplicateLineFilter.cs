using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal static class DuplicateLineFilter
{
    internal readonly record struct Candidate(long[] Ids, string[] Faces, double Score, int TraceId, DimLine Line)
    {
        private readonly double[]? _faceAlongMm;
        private readonly FaceDuplicates.Owner[]? _faceOwners;

        // Position of each of Faces along the line from its start, mm; empty when unknown, otherwise one per face.
        internal double[] FaceAlongMm
        {
            get => _faceAlongMm ?? [];
            init => _faceAlongMm = value.Length == 0 || value.Length == Faces.Length
                ? value
                : throw new ArgumentException("FaceAlongMm must have one position per face.", nameof(value));
        }

        // Element and weight of each of Faces, one per face; empty when unknown.
        internal FaceDuplicates.Owner[] FaceOwners
        {
            get => _faceOwners ?? [];
            init => _faceOwners = value.Length == 0 || value.Length == Faces.Length
                ? value
                : throw new ArgumentException("FaceOwners must have one owner per face.", nameof(value));
        }

        internal string[] CrossingFaces { get; init; } = [];
        internal string[] CornerFaces { get; init; } = [];

        // Faces of walls along the line: they leave with a removed line and are never taken by the winner.
        internal string[] AlongFaces { get; init; } = [];
    }

    internal readonly record struct Removal(bool SameFaces, int[] CoveringLines)
    {
        internal bool Similar { get; init; }
    }

    internal readonly record struct CandidateDecision(int ReferenceFaceCount, int DuplicateCount, int[] Partners, Removal? Removal);

    internal static CandidateDecision[] SelectSurvivingLines(IReadOnlyList<Candidate> candidates)
    {
        int count = candidates.Count;
        long[][] ids = [.. candidates.Select(static candidate => candidate.Ids)];
        HashSet<string>[] faceSets = [.. candidates.Select(static candidate => CollectUsableFaceKeys(candidate.Faces))];
        string[][] faces = [.. faceSets.Select(static set => set.ToArray())];
        DimLine[] lines = [.. candidates.Select(static candidate => candidate.Line)];
        // Diagnostics pair faces by key or by position (30 mm); removal below still decides by key sets, so a pair can be counted here and not removed.
        string[][] rawFaces = [.. candidates.Select(static candidate => candidate.Faces)];
        double[][] fromStartMm = [.. candidates.Select(static candidate => candidate.FaceAlongMm)];
        var diagnostics = ReferenceLedger.CountSharedDuplicates(ids, rawFaces, lines, fromStartMm, [.. candidates.Select(static candidate => candidate.FaceOwners)]);
        var removals = new Removal?[count];
        double[] scores = [.. candidates.Select(static candidate => candidate.Score)];
        int[] bands = OppositePass.GetScoreBands(scores, i =>
            [.. diagnostics.Partners[i].Where(partner => faceSets[i].SetEquals(faceSets[partner])
                || AreSimilarCandidates(candidates[i], candidates[partner]))]);
        int ComparePriority(int first, int second)
        {
            int byScore = bands[first].CompareTo(bands[second]);
            return byScore != 0 ? byScore : DimLine.CompareShiftDirection(lines[first], lines[second]);
        }

        int[] order = [.. Enumerable.Range(0, count).OrderBy(i => i, Comparer<int>.Create(ComparePriority))];
        var protectedTies = new bool[count];
        HashSet<string>[] heldFaces = [.. faceSets.Select(static set => new HashSet<string>(set, StringComparer.Ordinal))];
        foreach (int winner in order)
        {
            if (removals[winner] is not null || faceSets[winner].Count == 0)
            {
                continue;
            }

            foreach (int partner in diagnostics.Partners[winner])
            {
                if (removals[partner] is not null)
                {
                    continue;
                }

                bool same = faceSets[winner].SetEquals(faceSets[partner]);
                int priority = ComparePriority(winner, partner);
                if (same && priority == 0)
                {
                    protectedTies[winner] = protectedTies[partner] = true;
                }
                else if (priority < 0 && (same || AreSimilarCandidates(candidates[winner], candidates[partner])))
                {
                    removals[partner] = new Removal(same, [winner]) { Similar = !same };
                    heldFaces[winner].UnionWith(faceSets[partner].Where(face => !candidates[partner].AlongFaces.Contains(face)));
                }
            }
        }

        bands = OppositePass.GetScoreBands(scores, i => diagnostics.Partners[i]);
        RemoveCoveredLines(heldFaces, diagnostics.Partners, removals, protectedTies, ComparePriority);
        return [.. Enumerable.Range(0, count).Select(i =>
            new CandidateDecision(faces[i].Length, diagnostics.Counts[i], diagnostics.Partners[i], removals[i]))];
    }

    internal static bool AreSimilarCandidates(Candidate first, Candidate second)
    {
        HashSet<string> firstFaces = CollectUsableFaceKeys(first.Faces);
        HashSet<string> secondFaces = CollectUsableFaceKeys(second.Faces);
        if (firstFaces.Count == 0 || secondFaces.Count == 0
            || (!new HashSet<long>(first.Ids).Overlaps(second.Ids) && !SharesRoom(first.Line, second.Line)))
        {
            return false;
        }

        int shared = firstFaces.Count(secondFaces.Contains);
        double share = DimensionThresholds.SimilarLineSharedShare;
        // Деление, а не умножение: граница ровно 7 из 25 при доле 0,28 иначе промахивается на округлении.
        return shared > 0
            && (double)shared / firstFaces.Count >= share
            && (double)shared / secondFaces.Count >= share
            && HasSimilarGeometry(first.Line, second.Line);
    }

    private static HashSet<string> CollectUsableFaceKeys(IEnumerable<string> faces)
        => new(faces.Where(static face => face.Length > 0), StringComparer.Ordinal);

    private static bool SharesRoom(DimLine first, DimLine second)
        => new HashSet<long>(first.Rooms.Concat(first.EnteredRooms).Select(static room => ElementIdHelper.GetRaw(room.Id)))
            .Overlaps(second.Rooms.Concat(second.EnteredRooms).Select(static room => ElementIdHelper.GetRaw(room.Id)));

    private static bool HasSimilarGeometry(DimLine first, DimLine second)
    {
        if (!SegmentMergePredicate.AreParallel(first.Direction, second.Direction))
        {
            return false;
        }

        (double alongMin, double alongMax, double perp) = second.ProjectInto(first);
        if (Math.Abs((first.AlongMax - first.AlongMin) - (alongMax - alongMin)) > UnitManager.MmToFoot(DimensionThresholds.SimilarLineLengthMm))
        {
            return false;
        }

        double endTolerance = UnitManager.MmToFoot(DimensionThresholds.SimilarLineEndMm);
        if (Math.Abs(first.AlongMin - alongMin) > endTolerance || Math.Abs(first.AlongMax - alongMax) > endTolerance)
        {
            return false;
        }

        double overlap = Math.Min(first.AlongMax, alongMax) - Math.Max(first.AlongMin, alongMin);
        return overlap > UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm)
            && Math.Abs(first.PerpOffset - perp) <= UnitManager.MmToFoot(DimensionAnalysis.AdjacentPerpMm);
    }

    private static void RemoveCoveredLines(
        HashSet<string>[] faceSets,
        int[][] partners,
        Removal?[] removals,
        bool[] protectedTies,
        Func<int, int, int> comparePriority)
    {
        while (true)
        {
            var covered = new List<(int Index, int[] Supporters)>();
            for (int i = 0; i < faceSets.Length; i++)
            {
                if (removals[i] is not null || protectedTies[i] || faceSets[i].Count == 0)
                {
                    continue;
                }

                int[] supporters = FindCoveringLines(i, partners[i], faceSets, removals);
                if (supporters.Length > 1)
                {
                    covered.Add((i, supporters));
                }
            }

            covered = [.. covered.Where(candidate => !covered.Any(other => other.Index != candidate.Index
                && comparePriority(candidate.Index, other.Index) == 0
                && (candidate.Supporters.Contains(other.Index) || other.Supporters.Contains(candidate.Index))))];
            if (covered.Count == 0)
            {
                break;
            }

            int worst = covered[0].Index;
            foreach (var candidate in covered)
            {
                if (comparePriority(candidate.Index, worst) > 0)
                {
                    worst = candidate.Index;
                }
            }

            foreach (var candidate in covered.Where(candidate => comparePriority(candidate.Index, worst) == 0))
            {
                removals[candidate.Index] = new Removal(false, candidate.Supporters);
            }
        }

    }

    private static int[] FindCoveringLines(int index, int[] partners, HashSet<string>[] faces, Removal?[] removals)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var supporters = new List<int>();
        foreach (int partner in partners)
        {
            if (removals[partner] is not null || faces[index].IsSubsetOf(faces[partner]))
            {
                continue;
            }

            bool contributes = false;
            foreach (string face in faces[partner])
            {
                if (faces[index].Contains(face))
                {
                    covered.Add(face);
                    contributes = true;
                }
            }

            if (contributes)
            {
                supporters.Add(partner);
            }
        }

        return covered.Count == faces[index].Count ? supporters.ToArray() : [];
    }
}
