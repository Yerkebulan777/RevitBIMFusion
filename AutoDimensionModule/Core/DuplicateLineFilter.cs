using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal static class DuplicateLineFilter
{
    internal const double MmEpsilon = 1e-6;

    internal readonly record struct Candidate(long[] Ids, string[] Faces, double Score, int TraceId, DimLine Line)
    {
        private readonly double[]? _faceAlongMm;
        private readonly XYZ[]? _faceCenters;
        private readonly long[]? _faceHostIds;

        // Position of each of Faces along the line from its start, mm; empty when unknown, otherwise one per face.
        internal double[] FaceAlongMm
        {
            get => _faceAlongMm ?? [];
            init => _faceAlongMm = value.Length == 0 || value.Length == Faces.Length
                ? value
                : throw new ArgumentException("FaceAlongMm must have one position per face.", nameof(value));
        }

        // Physical 3D center of each of Faces; empty when unknown, otherwise one per face.
        internal XYZ[] FaceCenters
        {
            get => _faceCenters ?? [];
            init => _faceCenters = value.Length == 0 || value.Length == Faces.Length
                ? value
                : throw new ArgumentException("FaceCenters must have one center per face.", nameof(value));
        }

        // Host element Id of each of Faces; empty when unknown, otherwise one per face.
        internal long[] FaceHostIds
        {
            get => _faceHostIds ?? [];
            init => _faceHostIds = value.Length == 0 || value.Length == Faces.Length
                ? value
                : throw new ArgumentException("FaceHostIds must have one host ID per face.", nameof(value));
        }

        internal ILookup<long, PlanWallAxes.Axis>? WallAxes { get; init; }

        internal string[] CrossingFaces { get; init; } = [];
        internal string[] CornerFaces { get; init; } = [];
    }

    internal readonly record struct Removal(bool SameFaces, int[] CoveringLines)
    {
        internal bool Similar { get; init; }
    }

    internal readonly record struct CandidateDecision(int ReferenceFaceCount, int DuplicateCount, int[] Partners, Removal? Removal);

    // Adaptive pair gate: the overlap must reach half of the average length of the two lines,
    // so short lines pair on small overlaps and long lines need proportionally more.
    // Capped at the shorter length: a line fully covered by a much longer one (ratio above 3) still pairs.
    internal static double MinOverlapMm(DimLine first, DimLine second)
        => UnitManager.FootToMm(Math.Min((first.Length + second.Length) / 4.0, Math.Min(first.Length, second.Length)));

    internal static CandidateDecision[] SelectSurvivingLines(IReadOnlyList<Candidate> candidates, ILookup<long, PlanWallAxes.Axis>? wallAxes = null)
    {
        int count = candidates.Count;
        HashSet<string>[] faceSets = [.. candidates.Select(static candidate => CollectUsableFaceKeys(candidate.Faces))];
        DimLine[] lines = [.. candidates.Select(static candidate => candidate.Line)];
        var diagnostics = CountGeometricDuplicates(candidates);
        var removals = new Removal?[count];
        double[] scores = [.. candidates.Select(static candidate => candidate.Score)];
        int[] shiftScores = [.. lines.Select(static line => line.ShiftScore)];
        int[] bands = OppositePass.GetScoreBands(scores, i =>
            [.. diagnostics.Partners[i].Where(partner => HaveSameFaces(candidates[i], candidates[partner])
                || HasSimilarGeometry(lines[i], lines[partner]))]);
        int ComparePriority(int first, int second)
        {
            int byScore = bands[first].CompareTo(bands[second]);
            return byScore != 0 ? byScore : shiftScores[second].CompareTo(shiftScores[first]);
        }

        int[] order = [.. Enumerable.Range(0, count).OrderBy(i => i, Comparer<int>.Create(ComparePriority))];
        var protectedTies = new bool[count];
        Candidate[] heldFaces = [.. candidates];
        var winnerSides = new List<SidedFace>?[count];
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

                int priority = ComparePriority(winner, partner);
                if (priority > 0)
                {
                    continue;
                }

                bool same = HaveSameFaces(candidates[winner], candidates[partner]);
                if (same && priority == 0)
                {
                    protectedTies[winner] = protectedTies[partner] = true;
                }
                else if (priority < 0 && (same || (HasSimilarGeometry(lines[winner], lines[partner])
                    && TryAdoptTransferredFaces(heldFaces[winner], candidates[partner], wallAxes, ref winnerSides[winner]))))
                {
                    removals[partner] = new Removal(same, [winner]) { Similar = !same };
                    heldFaces[winner] = AdoptFaces(heldFaces[winner], heldFaces[partner], wallAxes);
                }
            }
        }

        bands = OppositePass.GetScoreBands(scores, i => diagnostics.Partners[i]);
        RemoveCoveredLines(heldFaces, diagnostics.Partners, removals, protectedTies, ComparePriority);
        return [.. Enumerable.Range(0, count).Select(i =>
            new CandidateDecision(faceSets[i].Count, diagnostics.Counts[i], diagnostics.Partners[i], removals[i]))];
    }

    internal static bool AreSimilarCandidates(Candidate first, Candidate second)
    {
        return IsCandidatePair(first, second)
            && MatchFaces(first, second).Length > 0
            && HasSimilarGeometry(first.Line, second.Line);
    }

    // Position along the line (mm) and side of the winner axis (-1, +1) of a face that takes part in the opposite-side segment rule.
    private readonly record struct SidedFace(double Along, int Side);

    // Checks the faces the winner would take from the loser and, when they are acceptable, records them in winnerSides,
    // so the sides of the winner's own faces are measured once and carried over as faces are adopted.
    private static bool TryAdoptTransferredFaces(
        Candidate winner,
        Candidate loser,
        ILookup<long, PlanWallAxes.Axis>? wallAxes,
        ref List<SidedFace>? winnerSides)
    {
        wallAxes ??= winner.WallAxes ?? loser.WallAxes;
        HashSet<int> matched = [.. MatchFaces(winner, loser).Select(static pair => pair.Second)];
        List<(int Index, double SignedOffset)> adopted = [];
        for (int i = 0; i < loser.Faces.Length; i++)
        {
            if (loser.Faces[i].Length == 0 || matched.Contains(i) || IsAuxiliaryFace(loser, i, wallAxes))
            {
                continue;
            }

            double signedOffset = MeasureSignedFaceOffset(winner.Line, loser, i, wallAxes);
            if (!PlanWallAxes.IsWithinWallAxisLimit(Math.Abs(signedOffset), DimensionThresholds.OwnWallMaxMm))
            {
                return false;
            }

            adopted.Add((i, signedOffset));
        }

        // Without face positions on either line the segment rule cannot be evaluated and is skipped.
        if (adopted.Count == 0 || winner.FaceAlongMm.Length != winner.Faces.Length || loser.FaceAlongMm.Length != loser.Faces.Length)
        {
            return true;
        }

        double[] projected = LoserAlongOnWinnerMm(winner, loser);
        SidedFace[] adoptedFaces =
        [
            .. adopted
                .Select(face => new SidedFace(projected[face.Index], SideOf(face.SignedOffset)))
                .Where(static face => face.Side != 0),
        ];
        winnerSides ??= MeasureWinnerSides(winner, wallAxes);
        if (!KeepsOppositeSideSegment(winnerSides, adoptedFaces))
        {
            return false;
        }

        winnerSides.AddRange(adoptedFaces);
        return true;
    }

    // Faces on opposite sides of the winner axis must be at least DuplicateShortSegmentMaxMm apart along the line;
    // only pairs that include an adopted face are blamed on the transfer. Faces on the axis take no part.
    private static bool KeepsOppositeSideSegment(List<SidedFace> winnerFaces, SidedFace[] adoptedFaces)
    {
        if (adoptedFaces.Length == 0)
        {
            return true;
        }

        (SidedFace Face, bool Adopted)[] faces =
        [
            .. winnerFaces.Select(static face => (face, false))
                .Concat(adoptedFaces.Select(static face => (face, true)))
                .OrderBy(static entry => entry.face.Along)
                .ThenBy(static entry => entry.Item2),
        ];
        for (int k = 0; k < faces.Length - 1; k++)
        {
            var (first, second) = (faces[k], faces[k + 1]);
            if ((first.Adopted || second.Adopted)
                && first.Face.Side != second.Face.Side
                && second.Face.Along - first.Face.Along < DimensionThresholds.DuplicateShortSegmentMaxMm - MmEpsilon)
            {
                return false;
            }
        }

        return true;
    }

    // The winner's own faces, except those on the axis and those on auxiliary walls (auxiliary faces are never blamed on a transfer).
    private static List<SidedFace> MeasureWinnerSides(Candidate winner, ILookup<long, PlanWallAxes.Axis>? wallAxes)
    {
        List<SidedFace> sides = [];
        for (int i = 0; i < winner.Faces.Length; i++)
        {
            if (winner.Faces[i].Length == 0 || IsAuxiliaryFace(winner, i, wallAxes))
            {
                continue;
            }

            int side = SideOf(MeasureSignedFaceOffset(winner.Line, winner, i, wallAxes));
            if (side != 0)
            {
                sides.Add(new SidedFace(winner.FaceAlongMm[i], side));
            }
        }

        return sides;
    }

    private static bool IsAuxiliaryFace(Candidate candidate, int faceIndex, ILookup<long, PlanWallAxes.Axis>? wallAxes)
        => wallAxes is not null
            && candidate.FaceHostIds.Length > faceIndex
            && candidate.FaceHostIds[faceIndex] != 0
            && PlanWallAxes.IsAuxiliaryHost(wallAxes[candidate.FaceHostIds[faceIndex]]);

    // Loser face positions in the winner's frame: along its direction, from the winner line start, mm.
    private static double[] LoserAlongOnWinnerMm(Candidate winner, Candidate loser)
    {
        double start = UnitManager.FootToMm(winner.Line.AlongMin);
        return [.. loser.Line.ProjectFacePositionsMm(loser.FaceAlongMm, winner.Line.Direction).Select(along => along - start)];
    }

    private static int SideOf(double signedOffset)
        => Math.Abs(signedOffset) <= PlanWallAxes.ParallelEpsilon ? 0 : Math.Sign(signedOffset);

    // At-threshold values in feet lose an ulp in the subtraction, so the comparison happens in mm with a tiny tolerance.
    internal static bool HasMinimumOverlap(double overlapFt, DimLine first, DimLine second)
        => UnitManager.FootToMm(overlapFt) >= MinOverlapMm(first, second) - MmEpsilon;

    internal static (int[] Counts, int[][] Partners) CountGeometricDuplicates(IReadOnlyList<Candidate> candidates)
    {
        var hits = Enumerable.Range(0, candidates.Count).Select(static _ => new HashSet<int>()).ToArray();
        var partners = Enumerable.Range(0, candidates.Count).Select(static _ => new List<int>()).ToArray();
        for (int i = 0; i < candidates.Count; i++)
        {
            for (int j = i + 1; j < candidates.Count; j++)
            {
                if (!IsCandidatePair(candidates[i], candidates[j]))
                {
                    continue;
                }

                var matches = MatchFaces(candidates[i], candidates[j]);
                if (matches.Length == 0)
                {
                    continue;
                }

                foreach (var pair in matches)
                {
                    hits[i].Add(pair.First);
                    hits[j].Add(pair.Second);
                }
                partners[i].Add(j);
                partners[j].Add(i);
            }
        }
        return ([.. hits.Select(static set => set.Count)], [.. partners.Select(static list => list.ToArray())]);
    }

    // Lines are related by a shared Id, a shared room, or both being RoomHole.
    private static bool AreRelated(Candidate first, Candidate second)
        => (first.Line.Weight == BoundaryWeight.RoomHole && second.Line.Weight == BoundaryWeight.RoomHole)
            || DimensionAnalysis.ShareRoom(first.Line, second.Line) || new HashSet<long>(first.Ids).Overlaps(second.Ids);

    private static HashSet<string> CollectUsableFaceKeys(IEnumerable<string> faces)
        => new(faces.Where(static face => face.Length > 0), StringComparer.Ordinal);

    private static bool HasSimilarGeometry(DimLine first, DimLine second)
    {
        if (!SegmentMergePredicate.AreParallel(first.Direction, second.Direction))
        {
            return false;
        }

        (double alongMin, double alongMax, _) = second.ProjectInto(first);
        if (UnitManager.FootToMm(Math.Abs((first.AlongMax - first.AlongMin) - (alongMax - alongMin))) > DimensionThresholds.SimilarLineLengthMm + MmEpsilon)
        {
            return false;
        }

        double endLimitMm = DimensionThresholds.SimilarLineEndMm + MmEpsilon;
        return UnitManager.FootToMm(Math.Abs(first.AlongMin - alongMin)) <= endLimitMm
            && UnitManager.FootToMm(Math.Abs(first.AlongMax - alongMax)) <= endLimitMm;
    }

    private static void RemoveCoveredLines(
        Candidate[] faceSets,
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
                if (removals[i] is not null || protectedTies[i] || faceSets[i].Faces.Length == 0)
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

    private static int[] FindCoveringLines(int index, int[] partners, Candidate[] faces, Removal?[] removals)
    {
        var covered = new HashSet<int>();
        var supporters = new List<int>();
        foreach (int partner in partners)
        {
            if (removals[partner] is not null)
            {
                continue;
            }

            var matches = MatchFaces(faces[index], faces[partner]);
            if (matches.Length == faces[index].Faces.Length)
            {
                continue;
            }

            if (matches.Any(pair => covered.Add(pair.First)))
            {
                supporters.Add(partner);
            }
            covered.UnionWith(matches.Select(static pair => pair.First));
        }

        return covered.Count == faces[index].Faces.Length ? supporters.ToArray() : [];
    }

    private static double MeasureSignedFaceOffset(DimLine winnerLine, Candidate source, int faceIndex, ILookup<long, PlanWallAxes.Axis>? wallAxes)
    {
        if (wallAxes is not null && source.FaceHostIds.Length > faceIndex)
        {
            long hostId = source.FaceHostIds[faceIndex];
            if (hostId != 0 && wallAxes.Contains(hostId))
            {
                double bestSigned = 0;
                double minGap = double.MaxValue;
                bool found = false;
                foreach (PlanWallAxes.Axis wall in wallAxes[hostId])
                {
                    double signedGap = PlanWallAxes.CalculateSignedWallGap(wall, winnerLine.ShiftNormal, winnerLine.PerpOffset);
                    double gap = Math.Abs(signedGap);
                    if (!found || gap < minGap)
                    {
                        minGap = gap;
                        bestSigned = signedGap;
                        found = true;
                    }
                }

                if (found)
                {
                    return bestSigned;
                }
            }
        }

        if (source.FaceCenters.Length > faceIndex)
        {
            return source.FaceCenters[faceIndex].DotProduct(winnerLine.ShiftNormal) - winnerLine.PerpOffset;
        }

        (_, _, double sourcePerp) = source.Line.ProjectInto(winnerLine);
        return sourcePerp - winnerLine.PerpOffset;
    }

    private static Candidate AdoptFaces(Candidate winner, Candidate loser, ILookup<long, PlanWallAxes.Axis>? wallAxes)
    {
        HashSet<int> matched = [.. MatchFaces(winner, loser).Select(static pair => pair.Second)];
        int[] taken =
        [
            .. Enumerable.Range(0, loser.Faces.Length).Where(i =>
                !matched.Contains(i)
                && !(loser.FaceHostIds.Length > i
                    && PlanWallAxes.IsFarAuxiliaryHost(wallAxes, loser.FaceHostIds[i], winner.Line))),
        ];
        double[] projected = LoserAlongOnWinnerMm(winner, loser);
        XYZ[] adoptedCenters = winner.FaceCenters.Length == winner.Faces.Length && loser.FaceCenters.Length == loser.Faces.Length
            ? [.. winner.FaceCenters, .. taken.Select(i => loser.FaceCenters[i])]
            : [];
        long[] adoptedHostIds = winner.FaceHostIds.Length == winner.Faces.Length && loser.FaceHostIds.Length == loser.Faces.Length
            ? [.. winner.FaceHostIds, .. taken.Select(i => loser.FaceHostIds[i])]
            : [];
        long[] adoptedIds = loser.FaceHostIds.Length == loser.Faces.Length
            ? [.. winner.Ids.Concat(taken.Select(i => loser.FaceHostIds[i]).Where(static id => id != 0)).Distinct()]
            : winner.Ids;
        return winner with
        {
            Ids = adoptedIds,
            Faces = [.. winner.Faces, .. taken.Select(i => loser.Faces[i])],
            FaceAlongMm = [.. winner.FaceAlongMm, .. taken.Select(i => projected[i])],
            FaceCenters = adoptedCenters,
            FaceHostIds = adoptedHostIds,
        };
    }

    private static bool HaveSameFaces(Candidate first, Candidate second)
        => first.Faces.Length == second.Faces.Length && MatchFaces(first, second).Length == first.Faces.Length;

    private static bool IsCandidatePair(Candidate first, Candidate second)
    {
        if (!SegmentMergePredicate.AreParallel(first.Line.Direction, second.Line.Direction, DimensionAnalysis.ParallelSin))
        {
            return false;
        }

        var projected = second.Line.ProjectInto(first.Line);
        double overlap = Math.Min(first.Line.AlongMax, projected.AlongMax) - Math.Max(first.Line.AlongMin, projected.AlongMin);
        double perpMm = UnitManager.FootToMm(Math.Abs(first.Line.PerpOffset - projected.PerpOffset));
        return perpMm <= DimensionThresholds.SmallRoomCollinearPerpMm + MmEpsilon
            && UnitManager.FootToMm(overlap) > DimensionThresholds.CornerJoinMm
            && HasMinimumOverlap(overlap, first.Line, second.Line)
            && AreRelated(first, second);
    }

    // One-to-one matches in two passes: first host duplicates (same wall host Id within FaceHostMm),
    // then geometric duplicates of the faces left over (position only within FaceGeometryMm, reference keys and weights ignored).
    private static (int First, int Second)[] MatchFaces(Candidate first, Candidate second)
    {
        if (first.FaceAlongMm.Length == 0 || second.FaceAlongMm.Length == 0)
        {
            return [];
        }

        double[] a = first.Line.ProjectFacePositionsMm(first.FaceAlongMm, first.Line.Direction);
        double[] b = second.Line.ProjectFacePositionsMm(second.FaceAlongMm, first.Line.Direction);
        int[] left = [.. Enumerable.Range(0, a.Length).Where(i => first.Faces[i].Length > 0 && Array.IndexOf(first.Faces, first.Faces[i]) == i).OrderBy(i => a[i])];
        int[] right = [.. Enumerable.Range(0, b.Length).Where(i => second.Faces[i].Length > 0 && Array.IndexOf(second.Faces, second.Faces[i]) == i).OrderBy(i => b[i])];
        var matches = new List<(int First, int Second)>();
        if (first.FaceHostIds.Length > 0 && second.FaceHostIds.Length > 0)
        {
            // Nearest pairs first, so a face is never taken from a closer partner.
            var pairs = new List<(int First, int Second)>();
            foreach (int i in left)
            {
                foreach (int j in right)
                {
                    if (FaceDuplicateRule.IsSameHost(first.FaceHostIds[i], second.FaceHostIds[j], a[i] - b[j]))
                    {
                        pairs.Add((i, j));
                    }
                }
            }

            var usedFirst = new bool[a.Length];
            var usedSecond = new bool[b.Length];
            foreach ((int i, int j) in pairs.OrderBy(pair => Math.Abs(a[pair.First] - b[pair.Second])))
            {
                if (!usedFirst[i] && !usedSecond[j])
                {
                    usedFirst[i] = usedSecond[j] = true;
                    matches.Add((i, j));
                }
            }

            left = [.. left.Where(i => !usedFirst[i])];
            right = [.. right.Where(j => !usedSecond[j])];
        }

        int k = 0;
        int m = 0;
        while (k < left.Length && m < right.Length)
        {
            double delta = a[left[k]] - b[right[m]];
            if (FaceDuplicateRule.IsGeometric(delta))
            {
                matches.Add((left[k++], right[m++]));
            }
            else if (delta < 0)
            {
                k++;
            }
            else
            {
                m++;
            }
        }

        return matches.ToArray();
    }
}
