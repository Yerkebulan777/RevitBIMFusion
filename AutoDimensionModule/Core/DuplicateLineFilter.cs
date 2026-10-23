using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal static class DuplicateLineFilter
{
    internal readonly record struct Candidate(long[] Ids, string[] Faces, double Score, int TraceId, DimLine Line)
    {
        internal string[] CrossingFaces { get; init; } = [];
        internal string[] CornerFaces { get; init; } = [];
    }
    internal readonly record struct Removal(bool SameFaces, int[] CoveringLines)
    {
        internal bool Similar { get; init; }
    }
    internal readonly record struct CandidateDecision(int ReferenceFaceCount, int DuplicateCount, int[] Partners, Removal? Removal);

    internal static string[][] DescribeCrossingExclusions(IReadOnlyList<Candidate> candidates, IReadOnlyList<string[]> owners)
    {
        long[][] ids = [.. candidates.Select(static candidate => candidate.Ids)];
        string[][] faces = [.. candidates.Select(static candidate => candidate.Faces)];
        DimLine[] lines = [.. candidates.Select(static candidate => candidate.Line)];
        var diagnostics = ReferenceLedger.CountSharedDuplicates(ids, faces, lines);
        var excluded = new string[candidates.Count][];
        for (int i = 0; i < candidates.Count; i++)
        {
            excluded[i] = [.. faces[i].Distinct().Where(face =>
                !candidates[i].CrossingFaces.Contains(face)
                && !candidates[i].CornerFaces.Contains(face)
                && diagnostics.Partners[i].Any(partner => owners[partner].Contains(face)))];
        }

        return excluded;
    }

    internal static CandidateDecision[] SelectSurvivingLines(IReadOnlyList<Candidate> candidates)
    {
        int count = candidates.Count;
        var ids = new long[count][];
        var faces = new string[count][];
        var faceSets = new HashSet<string>[count];
        var removals = new Removal?[count];
        var protectedTies = new bool[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = candidates[i].Ids;
            var faceSet = new HashSet<string>(candidates[i].Faces, StringComparer.Ordinal);
            faceSet.Remove("");
            faceSets[i] = faceSet;
            faces[i] = faceSet.ToArray();
            protectedTies[i] = candidates[i].CrossingFaces.Any(faceSet.Contains);
        }

        DimLine[] lines = [.. candidates.Select(static candidate => candidate.Line)];
        var diagnostics = ReferenceLedger.CountSharedDuplicates(ids, faces, lines);
        var indices = Enumerable.Range(0, count);
        var scorePriority = indices.OrderByDescending(i => candidates[i].Score)
            .ThenByDescending(i => GetTextMargin(i))
            .ThenBy(i => candidates[i].TraceId);
        int[] scoreOrder = [.. scorePriority.ThenBy(i => i)];
        foreach (int i in scoreOrder)
        {
            if (removals[i] is not null || faceSets[i].Count == 0)
            {
                continue;
            }

            foreach (int partner in PartnerOrder(i))
            {
                if (removals[partner] is not null)
                {
                    continue;
                }

                if (faceSets[i].SetEquals(faceSets[partner]))
                {
                    if (!protectedTies[partner] && candidates[i].Score > candidates[partner].Score)
                    {
                        removals[partner] = new Removal(true, [i]);
                    }
                    else if (candidates[i].Score == candidates[partner].Score)
                    {
                        protectedTies[i] = protectedTies[partner] = true;
                    }

                    continue;
                }

                if (!protectedTies[partner] && HasHigherPriority(i, partner) && faceSets[partner].IsSubsetOf(faceSets[i]) && AreSimilarCandidates(candidates[i], candidates[partner]))
                {
                    // shortcut: при уникальных гранях проигравшая остаётся целиком, без сокращения остатка; сокращать — когда появится перенос граней между цепочками.
                    removals[partner] = new Removal(false, [i]) { Similar = true };
                }
            }
        }

        int[] PartnerOrder(int index)
            => [.. diagnostics.Partners[index]
                .OrderByDescending(partner => HaveSameHost(index, partner))
                .ThenByDescending(partner => candidates[partner].Score)
                .ThenByDescending(GetTextMargin)
                .ThenBy(partner => candidates[partner].TraceId)];

        bool HaveSameHost(int index, int partner) => candidates[index].Line.HostId == candidates[partner].Line.HostId;

        bool HasHigherPriority(int index, int partner)
        {
            double first = candidates[index].Score;
            double second = candidates[partner].Score;
            return first > second
                || (first == second
                    && (GetTextMargin(index) > GetTextMargin(partner)
                        || (GetTextMargin(index) == GetTextMargin(partner) && candidates[index].TraceId < candidates[partner].TraceId)));
        }

        double GetTextMargin(int index) => candidates[index].Line.Score?.TextMargin ?? 0;

        var coveragePriority = indices.OrderByDescending(i => faceSets[i].Count).ThenBy(i => candidates[i].Score);
        int[] coverageOrder = [.. coveragePriority.ThenBy(i => candidates[i].TraceId).ThenBy(i => i)];
        foreach (int i in coverageOrder)
        {
            if (removals[i] is not null || protectedTies[i] || faceSets[i].Count == 0)
            {
                continue;
            }

            int[] supporters = FindCoveringLines(i, diagnostics.Partners[i], faceSets, removals, candidates);
            if (supporters.Length > 1)
            {
                removals[i] = new Removal(false, supporters);
            }
        }

        var decisions = new CandidateDecision[count];
        for (int i = 0; i < count; i++)
        {
            decisions[i] = new CandidateDecision(faces[i].Length, diagnostics.Counts[i], diagnostics.Partners[i], removals[i]);
        }

        return decisions;
    }

    // Победитель забирает только те похожие линии, все грани которых уже измеряет сам: уникальные и защищённые остаются.
    internal static bool AreSimilarCandidates(Candidate first, Candidate second)
    {
        HashSet<string> firstFaces = CollectUsableFaceKeys(first.Faces);
        HashSet<string> secondFaces = CollectUsableFaceKeys(second.Faces);
        if (firstFaces.Count == 0 || secondFaces.Count == 0 || !new HashSet<long>(first.Ids).Overlaps(second.Ids))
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

    private static int[] FindCoveringLines(int index, int[] partners, HashSet<string>[] faces, Removal?[] removals, IReadOnlyList<Candidate> candidates)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var supporters = new List<int>();
        var orderedPartners = partners.OrderBy(i => candidates[i].TraceId).ThenBy(i => i);
        foreach (int partner in orderedPartners)
        {
            if (removals[partner] is not null || faces[partner].Count <= faces[index].Count)
            {
                continue;
            }

            int sharedCount = 0;
            foreach (string face in faces[partner])
            {
                if (faces[index].Contains(face))
                {
                    sharedCount++;
                }
            }

            if (sharedCount == 0 || sharedCount == faces[index].Count)
            {
                continue;
            }

            supporters.Add(partner);
            foreach (string face in faces[partner])
            {
                if (faces[index].Contains(face))
                {
                    covered.Add(face);
                }
            }
        }

        if (covered.Count != faces[index].Count)
        {
            return [];
        }

        return supporters.ToArray();
    }
}
