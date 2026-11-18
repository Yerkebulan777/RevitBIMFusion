using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class SharedFaceMerger
{
    internal static RunLines Merge(DimensionRunContext context, RunLines input)
    {
        List<DimLine> lines = input.PerimeterFirst;
        var cache = new MergeCache(context);
        while (FindMerge(cache, lines) is { } next)
        {
            DimLine left = lines[next.Left];
            DimLine right = lines[next.Right];
            DimLine joined = next.Line with
            {
                TraceId = context.Scoring.TraceIds.Allocate(left.TraceId, right.TraceId),
                RemovedReferenceKeys = [.. left.RemovedReferenceKeys.Union(right.RemovedReferenceKeys, StringComparer.Ordinal)],
            };
            DimLineJournal.LogStageMessage(DimLineStyles.SharedMerge,
                $"#{left.TraceId}+#{right.TraceId}->#{joined.TraceId} pair {DimLineScore.FormatValue(next.PairScore)}, line {DimLineScore.FormatValue(joined.Score!.Value.Total)}");
            lines.RemoveAt(next.Right);
            lines.RemoveAt(next.Left);
            lines.Add(joined);
        }

        if (lines.Count == input.Rooms.Count + input.Perimeter.Count)
        {
            return input;
        }

        return RunLines.FromLines(context.Scoring.RefreshCrowding(lines));
    }

    private readonly record struct PairGeometry(MergeFrame Frame, double DistanceSquared, DimPairScore BaseScore, double FacesShare);

    // A surviving line's geometry and retained references stay fixed. Only the live neighbours and support usage change.
    private sealed class MergeCache(DimensionRunContext context)
    {
        private readonly Dictionary<(DimLine Left, DimLine Right), PairGeometry?> _pairs = [];
        private readonly Dictionary<DimLine, ChainFact?> _facts = [];
        private readonly Dictionary<DimLine, DimLineCrowding.PreparedLine> _crowding = [];

        internal DimensionRunContext Context { get; } = context;

        internal PairGeometry? GetPair(DimLine left, DimLine right)
        {
            if (!_pairs.TryGetValue((left, right), out PairGeometry? found))
            {
                MergeFrame frame = MergeFrame.Create(left, right);
                if (RoomLineMerger.GetGapRejectionReason(frame, DimensionThresholds.MergeMaxPerpMm) is null)
                {
                    double along = Math.Max(0, -frame.AlongOverlap);
                    double across = frame.Frame.PerpOffset - frame.ItemPerpOffset;
                    (DimPairScore score, double facesShare) = RoomLineMerger.CalculateBasePairScore(left, right, frame, Context.Scoring.GapWalls);
                    found = new(frame, along * along + across * across, score, facesShare);
                }

                _pairs.Add((left, right), found);
            }

            return found;
        }

        internal ChainFact? GetFact(DimLine line)
        {
            if (!_facts.TryGetValue(line, out ChainFact? fact))
            {
                fact = DimensionChainRequests.CreateRetainedChainFact(Context, line, Context.ReferencesOf(line));
                _facts.Add(line, fact);
            }

            return fact;
        }

        internal double CurrentTotal(DimLine line, IReadOnlyList<DimLine> lines)
        {
            if (!_crowding.TryGetValue(line, out DimLineCrowding.PreparedLine prepared))
            {
                prepared = DimLineCrowding.Prepare(line, Context.Scoring.GapObstacles);
                _crowding.Add(line, prepared);
            }

            return DimLineCrowding.RecalculateCrowdingAndCrossings(prepared, lines).Score!.Value.Total;
        }
    }

    private static (int Left, int Right, DimLine Line, double PairScore)? FindMerge(MergeCache cache, List<DimLine> lines)
    {
        XYZ[][] faceCenters = [.. lines.Select(line => PairingFaceCenters(cache.Context, line))];
        var support = new SupportUsage();
        foreach (DimLine line in lines)
        {
            support.Add(line);
        }

        var candidates = new List<(int Left, int Right, MergeFrame Frame, double DistanceSquared, double Score)>();
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine left = lines[i];
            if (left.Weight == BoundaryWeight.Invisible)
            {
                continue;
            }

            for (int j = i + 1; j < lines.Count; j++)
            {
                DimLine right = lines[j];
                if (right.Weight == BoundaryWeight.Invisible
                    || !FacesCoincide(faceCenters[i], faceCenters[j]))
                {
                    continue;
                }

                if (cache.GetPair(left, right) is not PairGeometry geometry)
                {
                    continue;
                }

                double score = RoomLineMerger.CompletePairScore(geometry.BaseScore, geometry.FacesShare, left, right, support).Total;
                if (RoomMergePair.PassesSharedMergeScore(score, DimensionThresholds.MergePairMinScore))
                {
                    candidates.Add((i, j, geometry.Frame, geometry.DistanceSquared, score));
                }
            }
        }

        var totals = new Dictionary<DimLine, double>();
        foreach (var candidate in candidates.OrderBy(static pair => pair.DistanceSquared).ThenByDescending(static pair => pair.Score)
                     .ThenBy(static pair => pair.Left).ThenBy(static pair => pair.Right))
        {
            DimLine left = lines[candidate.Left];
            DimLine right = lines[candidate.Right];
            DimLine[] neighbours = [.. lines.Where((_, index) => index != candidate.Left && index != candidate.Right)];
            double average = (GetTotal(left) + GetTotal(right)) / 2;
            if (ChooseAxis(cache, candidate.Frame, left, right, neighbours, average) is DimLine joined)
            {
                return (candidate.Left, candidate.Right, joined, candidate.Score);
            }
        }

        return null;

        double GetTotal(DimLine line)
        {
            if (!totals.TryGetValue(line, out double total))
            {
                total = cache.CurrentTotal(line, lines);
                totals.Add(line, total);
            }

            return total;
        }
    }

    private static DimLine? ChooseAxis(MergeCache cache, MergeFrame frame, DimLine left, DimLine right, DimLine[] neighbours, double average)
    {
        DimensionRunContext context = cache.Context;
        PreparedDimensionReferences references = context.MergeReferences(left, right);
        if (references.Faces.Count < 2
            || cache.GetFact(left) is not ChainFact first
            || cache.GetFact(right) is not ChainFact second)
        {
            return null;
        }

        ChainFact[] parents = [first, second];
        DimLine? best = null;
        foreach (double offset in RoomMergePair.EnumeratePlanAxisOffsets(frame))
        {
            RoomLineCornerJoin.AxisSpan axis = RoomLineMerger.ChoosePlanMergeAxis(frame, offset, left, right, context.Scoring);
            if (RoomMergePair.GetPlanAxisRejectionReason(frame, frame.CreateSpanAtOffset(offset), context.Scoring.GapWalls, context.Scoring.Own, checkCollinearOwnWalls: true) is not null)
            {
                continue;
            }

            DimLine joined = RoomLineMerger.WithPerimeterWallAxes(RoomLineMerger.BuildMergedLine(frame, axis), context.Scoring.GapWalls) with
            {
                ReferenceMiss = references.Miss,
            };
            if (DimensionChainRequests.CreateRetainedChainFact(context, joined, references) is not ChainFact fact
                || DimensionAnalysis.HasNearWitnesses(fact, DimensionThresholds.FacePickMm)
                || !RoomLineMerger.PreservesFinalMeasurements(parents, fact))
            {
                continue;
            }

            DimLine scored = DimensionChainRequests.ScoreRetainedSource(context, joined, references.Faces, neighbours);
            DimLineScore score = scored.Score!.Value;
            if (RoomMergePair.PassesSharedMergeScore(score.GateTotal, DimensionThresholds.MergeLineMinScore)
                && score.Total >= average
                && (best is null || score.Total > best.Score!.Value.Total)
                && !AddsDuplicateSegments(cache, first, second, fact, neighbours))
            {
                best = scored with
                {
                    ReferenceKeys = [.. fact.Witnesses.OrderBy(static witness => witness.AlongMm).Select(static witness => witness.ReferenceKey)],
                };
            }
        }

        return best;
    }

    private static bool AddsDuplicateSegments(MergeCache cache, ChainFact first, ChainFact second, ChainFact joined, DimLine[] neighbours)
    {
        foreach (DimLine line in neighbours)
        {
            if (cache.GetFact(line) is not ChainFact other || FaceDuplicates.Collect(joined, other) is not { Length: > 0 } after)
            {
                continue;
            }

            // The candidate has no trace ID yet. Match against the same neighbour and either parent.
            FaceDuplicates.Duplicate[] before =
            [
                .. FaceDuplicates.Collect(first, other).Concat(FaceDuplicates.Collect(second, other))
                    .Select(duplicate => duplicate with { Left = joined.TraceId }),
            ];
            if (FaceDuplicates.HasNewSegments(before, after))
            {
                return true;
            }
        }

        return false;
    }

    // Грани линии для подбора пар склейки 14: текущие не-Grid грани плюс снятые этапом 13 (RemovedReferenceKeys), по центрам в плане.
    private static XYZ[] PairingFaceCenters(DimensionRunContext context, DimLine line)
    {
        List<PlanLineDimensioner.PickedFace> faces = context.FacesOf(line);
        HashSet<string> retained = [.. faces.Select(static face => face.StableKey)];
        return [.. faces
            .Concat(context.Faces.Resolve(line.RemovedReferenceKeys).Where(face => !retained.Contains(face.StableKey)))
            .Where(static face => face.Host != WitnessHost.Grid)
            .Select(static face => VectorHelper.CalculateCentroid(face.Corners))];
    }

    // Совпадение граней — только геометрическое: план центров двух граней ближе FaceGeometryMm (любой элемент, любой Id).
    private static bool FacesCoincide(XYZ[] left, XYZ[] right)
    {
        foreach (XYZ first in left)
        {
            foreach (XYZ second in right)
            {
                if (FaceDuplicateRule.IsGeometric(UnitManager.FootToMm(PlanarMath.DistanceXy(first, second))))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
