namespace AutoDimensionModule.Core;

internal static class DuplicateLineFilter
{
    internal readonly record struct Candidate(long[] Ids, string[] Faces, double Score, int TraceId);
    internal readonly record struct Removal(bool SameFaces, int[] CoveringLines);
    internal readonly record struct CandidateDecision(int ReferenceFaceCount, int DuplicateCount, int[] Partners, Removal? Removal);

    internal static CandidateDecision[] Apply(IReadOnlyList<Candidate> candidates)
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
        }

        var diagnostics = ReferenceLedger.CountSharedDuplicates(ids, faces);
        var indices = Enumerable.Range(0, count);
        var scorePriority = indices.OrderByDescending(i => candidates[i].Score).ThenBy(i => candidates[i].TraceId);
        int[] scoreOrder = [.. scorePriority.ThenBy(i => i)];
        foreach (int i in scoreOrder)
        {
            if (removals[i] is not null || faceSets[i].Count == 0)
            {
                continue;
            }

            foreach (int partner in diagnostics.Partners[i])
            {
                if (removals[partner] is not null || !faceSets[i].SetEquals(faceSets[partner]))
                {
                    continue;
                }

                if (candidates[i].Score > candidates[partner].Score)
                {
                    removals[partner] = new Removal(true, [i]);
                }
                else if (candidates[i].Score == candidates[partner].Score)
                {
                    protectedTies[i] = protectedTies[partner] = true;
                }
            }
        }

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
            decisions[i] = new CandidateDecision(faceSets[i].Count, diagnostics.Counts[i], diagnostics.Partners[i], removals[i]);
        }

        return decisions;
    }

    private static int[] FindCoveringLines(int index, int[] partners, HashSet<string>[] faces, Removal?[] removals, IReadOnlyList<Candidate> candidates)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var supporters = new List<int>();
        var orderedPartners = partners.OrderBy(i => candidates[i].TraceId).ThenBy(i => i);
        foreach (int partner in orderedPartners)
        {
            if (removals[partner] is not null)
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

            // Полное покрытие одной линией не относится к правилу составных дублей.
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
