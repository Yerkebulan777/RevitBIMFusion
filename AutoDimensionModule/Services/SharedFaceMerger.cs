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
        while (TryMergeNext(cache, lines, DimLineStyles.References))
        {
        }

        if (lines.Count == input.Rooms.Count + input.Perimeter.Count)
        {
            return input;
        }

        return RunLines.FromLines(context.Scoring.RefreshCrowding(lines));
    }

    internal static bool TryMergeNext(MergeCache cache, List<DimLine> lines, string logStyle)
    {
        if (FindMerge(cache, lines) is not { } next)
        {
            return false;
        }

        ApplyMerge(cache, lines, next.Left, next.Right, next.Line, next.PairScore, logStyle);
        return true;
    }

    internal static bool TryMergeLineAtFace(MergeCache cache, List<DimLine> lines, int lineIndex, XYZ faceCenter, string logStyle)
    {
        DimLine source = lines[lineIndex];
        if (source.Weight == BoundaryWeight.Invisible)
        {
            return false;
        }

        var support = new SupportUsage();
        foreach (DimLine line in lines)
        {
            support.Add(line);
        }

        var candidates = new List<(int Left, int Right, MergeFrame Frame, double DistanceSquared, double Score)>();
        for (int j = 0; j < lines.Count; j++)
        {
            if (j == lineIndex)
            {
                continue;
            }

            DimLine other = lines[j];
            if (other.Weight == BoundaryWeight.Invisible
                || !(FaceCoincidesWithAny(faceCenter, cache.GetPairingFaceCenters(other)) || EndsMeet(cache, source, other)))
            {
                continue;
            }

            int leftIndex = Math.Min(lineIndex, j);
            int rightIndex = Math.Max(lineIndex, j);
            DimLine left = lines[leftIndex];
            DimLine right = lines[rightIndex];
            if (cache.GetPair(left, right) is not PairGeometry geometry)
            {
                continue;
            }

            double score = RoomLineMerger.CompletePairScore(geometry.BaseScore, geometry.FacesShare, left, right, support).Total;
            if (RoomMergePair.PassesSharedMergeScore(score, DimensionThresholds.MergePairMinScore))
            {
                candidates.Add((leftIndex, rightIndex, geometry.Frame, geometry.DistanceSquared, score));
            }
            else
            {
                cache.Skip(left, right, PairScoreReason(score));
            }
        }

        if (FindBestCandidate(cache, lines, candidates) is not { } next)
        {
            return false;
        }

        ApplyMerge(cache, lines, next.Left, next.Right, next.Line, next.PairScore, logStyle);
        return true;
    }

    private static void ApplyMerge(MergeCache cache, List<DimLine> lines, int leftIndex, int rightIndex, DimLine joinedLine, double pairScore, string logStyle)
    {
        DimLine left = lines[leftIndex];
        DimLine right = lines[rightIndex];
        DimLine joined = joinedLine with
        {
            TraceId = cache.Context.Scoring.TraceIds.Allocate(left.TraceId, right.TraceId),
            RemovedReferenceKeys = [.. left.RemovedReferenceKeys.Union(right.RemovedReferenceKeys, StringComparer.Ordinal)],
        };
        DimLineJournal.LogStageMessage(logStyle,
            $"#{left.TraceId}+#{right.TraceId}->#{joined.TraceId} pair {DimLineScore.FormatValue(pairScore)}, line {DimLineScore.FormatValue(joined.Score!.Value.Total)}");
        lines.RemoveAt(rightIndex);
        lines.RemoveAt(leftIndex);
        lines.Add(joined);
    }

    internal readonly record struct PairGeometry(MergeFrame Frame, double DistanceSquared, DimPairScore BaseScore, double FacesShare);

    // A surviving line's geometry and retained references stay fixed. Only the live neighbours and support usage change.
    internal sealed class MergeCache(DimensionRunContext context)
    {
        private readonly Dictionary<(DimLine Left, DimLine Right), PairGeometry?> _pairs = [];
        private readonly Dictionary<DimLine, ChainFact?> _facts = [];
        private readonly Dictionary<DimLine, DimLineCrowding.PreparedLine> _crowding = [];
        private readonly Dictionary<DimLine, XYZ[]> _pairingFaceCenters = [];

        private readonly HashSet<(int Left, int Right, string Reason)> _skipped = [];

        internal DimensionRunContext Context { get; } = context;

        // Pairs with coinciding faces that were not merged: one journal line per pair and reason.
        internal void Skip(DimLine left, DimLine right, string reason)
        {
            if (_skipped.Add((left.TraceId, right.TraceId, reason)))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References, $"#{left.TraceId}+#{right.TraceId} merge skipped: {reason}");
            }
        }

        internal PairGeometry? GetPair(DimLine left, DimLine right)
        {
            if (!_pairs.TryGetValue((left, right), out PairGeometry? found))
            {
                MergeFrame frame = MergeFrame.Create(left, right);
                double maxPerpMm = DimensionAnalysis.MaxCandidatePerpMm(DimensionAnalysis.ShareRoom(left, right));
                if (RoomLineMerger.GetGapRejectionReason(frame, maxPerpMm) is not { } gapMiss)
                {
                    double along = Math.Max(0, -frame.AlongOverlap);
                    double across = frame.Frame.PerpOffset - frame.ItemPerpOffset;
                    (DimPairScore score, double facesShare) = RoomLineMerger.CalculateBasePairScore(left, right, frame, Context.Scoring.GapWalls);

                    // Стык концов в пределах FaceGeometryMm заменяет общую грань в балле пары: линии продолжают одна другую.
                    if (VectorHelper.IsParallel(left.Direction, right.Direction) && FaceDuplicateRule.IsGeometric(EndsGapMm(frame)))
                    {
                        facesShare = 1;
                    }

                    found = new(frame, along * along + across * across, score, facesShare);
                }
                else
                {
                    Skip(left, right, $"gap: {gapMiss} (max perp {maxPerpMm} mm)");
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

        internal XYZ[] GetPairingFaceCenters(DimLine line)
        {
            if (!_pairingFaceCenters.TryGetValue(line, out XYZ[]? centers))
            {
                centers = PairingFaceCenters(Context, line);
                _pairingFaceCenters.Add(line, centers);
            }

            return centers;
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
        XYZ[][] faceCenters = [.. lines.Select(cache.GetPairingFaceCenters)];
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
                    || !(FacesCoincide(faceCenters[i], faceCenters[j]) || EndsMeet(cache, left, right)))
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
                else
                {
                    cache.Skip(left, right, PairScoreReason(score));
                }
            }
        }

        return FindBestCandidate(cache, lines, candidates);
    }

    private static (int Left, int Right, DimLine Line, double PairScore)? FindBestCandidate(
        MergeCache cache,
        List<DimLine> lines,
        List<(int Left, int Right, MergeFrame Frame, double DistanceSquared, double Score)> candidates)
    {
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
        if (references.Faces.Count < 2)
        {
            cache.Skip(left, right, "fewer than 2 reference faces");
            return null;
        }

        if (cache.GetFact(left) is not ChainFact first || cache.GetFact(right) is not ChainFact second)
        {
            cache.Skip(left, right, "no chain fact for a parent");
            return null;
        }

        ChainFact[] parents = [first, second];
        DimLine? best = null;
        List<string>? why = null;
        foreach (double offset in RoomMergePair.EnumeratePlanAxisOffsets(frame))
        {
            RoomLineCornerJoin.AxisSpan axis = RoomLineMerger.ChoosePlanMergeAxis(frame, offset, left, right, context.Scoring);
            if (RoomMergePair.GetAxisRejectionReason(frame, frame.CreateSpanAtOffset(offset), context.Scoring.GapWalls, context.Scoring.Own) is { } axisMiss)
            {
                Reject(axisMiss);
                continue;
            }

            DimLine joined = RoomLineMerger.WithPerimeterWallAxes(RoomLineMerger.BuildMergedLine(frame, axis), context.Scoring.GapWalls) with
            {
                ReferenceMiss = references.Miss,
            };
            (ChainFact? fact, string? joinMiss) = RoomLineMerger.GetJoinRejection(context, joined, references, parents);
            if (joinMiss is not null)
            {
                Reject(joinMiss);
                continue;
            }

            DimLine scored = DimensionChainRequests.ScoreRetainedSource(context, joined, references.Faces, neighbours);
            DimLineScore score = scored.Score!.Value;
            if (!RoomMergePair.PassesSharedMergeScore(score.GateTotal, DimensionThresholds.MergeLineMinScore))
            {
                Reject($"line gate score {DimLineScore.FormatValue(score.GateTotal)} (min {DimLineScore.FormatValue(DimensionThresholds.MergeLineMinScore)})");
            }
            else if (score.Total < average)
            {
                Reject($"line score {DimLineScore.FormatValue(score.Total)} below parents average {DimLineScore.FormatValue(average)}");
            }
            else if (best is not null && score.Total <= best.Score!.Value.Total)
            {
                Reject("not better than the best axis so far");
            }
            else if (AddsDuplicateSegments(cache, first, second, fact!, neighbours))
            {
                Reject("adds duplicate segments");
            }
            else
            {
                best = scored with
                {
                    ReferenceKeys = [.. fact!.Witnesses.OrderBy(static witness => witness.AlongMm).Select(static witness => witness.ReferenceKey)],
                };
            }

            // The text is built only for a rejected axis, so accepted pairs pay nothing for the journal.
            void Reject(string reason) => (why ??= []).Add($"axis {DimLineScore.FormatValue(UnitManager.FootToMm(offset))}: {reason}");
        }

        if (best is null)
        {
            cache.Skip(left, right, string.Join("; ", why ?? []));
        }

        return best;
    }

    private static string PairScoreReason(double score)
        => $"pair score {DimLineScore.FormatValue(score)} (needs >1 and >= {DimLineScore.FormatValue(DimensionThresholds.MergePairMinScore)})";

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

    // Грани линии для подбора пар склейки этапа 13: текущие не-Grid грани плюс снятые дубли (RemovedReferenceKeys), по центрам в плане.
    private static XYZ[] PairingFaceCenters(DimensionRunContext context, DimLine line)
    {
        List<PlanLineDimensioner.PickedFace> faces = context.FacesOf(line);
        HashSet<string> retained = [.. faces.Select(static face => face.StableKey)];
        List<PlanLineDimensioner.PickedFace> removed = context.Faces.Resolve(line.RemovedReferenceKeys)
            .Where(face => !retained.Contains(face.StableKey)).ToList();
        return [.. faces.Concat(removed)
            .Where(static face => face.Host != WitnessHost.Grid)
            .Select(static face => VectorHelper.CalculateCentroid(face.Corners))];
    }

    // Совпадение граней — только геометрическое: центры двух граней в плане не дальше FaceGeometryMm, элемент, Id и вес не учитываются.
    // Отличие от дублей 10/13 (отступ вдоль общей оси): сравнивается полное положение грани в плане, вдоль и поперёк сразу.
    private static bool FacesCoincide(XYZ[] left, XYZ[] right)
    {
        foreach (XYZ first in left)
        {
            if (FaceCoincidesWithAny(first, right))
            {
                return true;
            }
        }

        return false;
    }

    // Запасной признак пары, когда общей грани нет (грань снята или передана раньше): параллельные линии стыкуются концами,
    // ближайшие концы вдоль оси различаются не больше чем на FaceGeometryMm. Зазор поперёк и баллы проверяются дальше как обычно.
    // Расстояние между ближайшими концами двух линий вдоль оси рамки, мм; при перекрытии линий это расстояние между концом одной и началом другой.
    private static double EndsGapMm(MergeFrame frame) => Math.Min(
        Math.Abs(UnitManager.FootToMm(frame.ItemAlongMin - frame.Frame.AlongMax)),
        Math.Abs(UnitManager.FootToMm(frame.Frame.AlongMin - frame.ItemAlongMax)));

    private static bool EndsMeet(MergeCache cache, DimLine left, DimLine right)
    {
        if (!VectorHelper.IsParallel(left.Direction, right.Direction))
        {
            return false;
        }

        MergeFrame frame = MergeFrame.Create(left, right);
        double gapMm = EndsGapMm(frame);
        if (FaceDuplicateRule.IsGeometric(gapMm))
        {
            return true;
        }

        // Близкая пара без общей грани и без стыка концов: одна строка журнала, чтобы видеть, почему она не рассматривалась.
        if (gapMm <= DimensionThresholds.NearMissEndsMm
            && UnitManager.WholeMmWithin(frame.Frame.PerpOffset, frame.ItemPerpOffset, DimensionThresholds.NearMissEndsMm))
        {
            cache.Skip(left, right, $"no shared face, ends {DimLineScore.FormatValue(gapMm)} mm apart (needs <= {DimensionThresholds.FaceGeometryMm} mm)");
        }

        return false;
    }

    private static bool FaceCoincidesWithAny(XYZ faceCenter, XYZ[] others)
    {
        foreach (XYZ other in others)
        {
            double distanceMm = UnitManager.FootToMm(PlanarMath.DistanceXy(faceCenter, other));
            if (FaceDuplicateRule.IsGeometric(distanceMm))
            {
                return true;
            }
        }

        return false;
    }
}
