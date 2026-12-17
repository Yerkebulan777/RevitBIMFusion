using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PlanGridRemoval
{
    internal sealed record Result(PlanEvaluation.Chain[] Chains, int[][] References, ChainFact[] Required, PlanEvaluation.Result Evaluation)
    {
        internal PlanKey Key => Evaluation.Key;
        internal double PerpendicularMm { get; init; }
        internal int Layouts { get; init; }
    }
    private sealed record Candidate(int Chain, int Reference, BoundaryWeight Weight, string Key);
    private sealed record Trial(Result State, string Rejection, int Layouts = 0);

    internal static Result Run(PlanEvaluation.Chain[] original, Func<ChainFact, LabelMetrics, LabelPoint, List<LayoutLabel>> prepareLabels, Func<int, int[], IReadOnlyList<PlanEvaluation.Chain>, PlanEvaluation.Chain?> prepareChain, Action<string>? log = null)
    {
        int[] all = [.. Enumerable.Range(0, original.Length)];
        int[] axes = new int[original.Length];
        PlanEvaluation.Chain[] chains = [.. original];
        int[][] references = [.. original.Select(static chain => Enumerable.Range(0, chain.Fact.Witnesses.Count).ToArray())];
        ChainFact[] required = [.. original.Select(static chain => chain.Fact)];
        var evaluator = new PlanEvaluation(chains, prepareLabels) { CaptureLayout = true };
        PlanEvaluation.Result evaluation = evaluator.EvaluatePlan(all, axes, layout: true);
        var state = new Result(chains, references, required, evaluation) { PerpendicularMm = MeasurePerpendicular(evaluation.Details?.Layout) };
        int layouts = evaluator.LayoutEvaluations;
        bool changed;
        do
        {
            changed = false;
            foreach (Candidate candidate in FindCandidates(state.Chains, state.Evaluation))
            {
                WitnessFact grid = state.Chains[candidate.Chain].Fact.Witnesses[candidate.Reference];
                string kind = grid.Host == WitnessHost.Grid ? "Grid" : "Reference";
                Trial trial = EvaluateRemoval(state, candidate, original, prepareLabels, prepareChain);
                layouts += trial.Layouts;
                string outcome = trial.Rejection.Length == 0 ? "removed" : "kept " + trial.Rejection;
                log?.Invoke($"#{state.Chains[candidate.Chain].Fact.TraceId} plan {kind} {grid.HostId}: {outcome}; across {Format(state.PerpendicularMm)} -> {Format(trial.State.PerpendicularMm)} mm; U{trial.State.Key.U} C{trial.State.Key.C}");
                if (trial.Rejection.Length > 0)
                {
                    continue;
                }
                state = trial.State;
                changed = true;
                break;
            }
        } while (changed);
        return state with { Layouts = layouts };
    }

    private static Trial EvaluateRemoval(Result current, Candidate candidate, PlanEvaluation.Chain[] original, Func<ChainFact, LabelMetrics, LabelPoint, List<LayoutLabel>> prepareLabels, Func<int, int[], IReadOnlyList<PlanEvaluation.Chain>, PlanEvaluation.Chain?> prepareChain)
    {
        if (current.References[candidate.Chain].Length <= 2)
        {
            return new(current, "less than two references");
        }
        int[] kept = [.. current.References[candidate.Chain].Where((_, i) => i != candidate.Reference)];
        WitnessFact[] expected = [.. kept.Select(i => original[candidate.Chain].Fact.Witnesses[i])];
        PlanEvaluation.Chain? prepared = prepareChain(candidate.Chain, kept, current.Chains);
        if (prepared is null || prepared.Fact.Witnesses.Count < 2 || !prepared.Fact.Witnesses.SequenceEqual(expected))
        {
            return new(current, "unusable geometry or references");
        }
        PlanEvaluation.Chain[] chains = [.. current.Chains];
        chains[candidate.Chain] = prepared;
        int[][] references = [.. current.References];
        references[candidate.Chain] = kept;
        ChainFact[] required = [.. current.Required];
        required[candidate.Chain] = original[candidate.Chain].Fact with { Witnesses = expected };
        var evaluator = new PlanEvaluation(chains, prepareLabels, original) { CaptureLayout = true };
        int[] all = [.. Enumerable.Range(0, original.Length)];
        int[] axes = new int[original.Length];
        PlanEvaluation.Result evaluation = evaluator.EvaluatePlan(all, axes, layout: true);
        var next = new Result(chains, references, required, evaluation) { PerpendicularMm = MeasurePerpendicular(evaluation.Details?.Layout) };
        string rejection = GetRejection(next, current);
        return new(next, rejection, evaluator.LayoutEvaluations);
    }

    private static string GetRejection(Result next, Result before)
    {
        if (next.Evaluation.Details?.Layout is null || double.IsNaN(next.PerpendicularMm) || double.IsInfinity(next.PerpendicularMm))
        {
            return "incomplete layout";
        }
        if (next.Key.U > before.Key.U || next.Key.C > before.Key.C)
        {
            return "text quality";
        }
        if (next.Key.HasDepthViolation || !next.Key.DuplicatesNoWorseThan(before.Key) || next.Key.X > before.Key.X)
        {
            return "geometry";
        }
        ChainFact[] actual = [.. next.Chains.Select(static chain => chain.Fact)];
        PlanVerification.Measurements coverage = PlanVerification.VerifyMeasurements(next.Required, actual, unread: 0);
        if (coverage.MustRollback)
        {
            return "required measurements";
        }
        double toleranceMm = UnitManager.FootToMm(LabelLayoutConfig.GeometryTolerance);
        bool improves = next.PerpendicularMm + toleranceMm < before.PerpendicularMm;
        string rejection = improves ? string.Empty : "no across improvement";
        return rejection;
    }
    // Placed candidates for a captured layout: defaults rebuilt, then forecast over the plan positions.
    private static LabelCandidate[] ExpandPlaced((LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result) layout)
        => LabelForecast.BuildCandidates(layout.Result.Plans, [.. layout.Labels.Select(LabelCandidates.CreateDefaultCandidate)]);

    private static double AcrossShift(LayoutLabel label, LabelCandidate placed)
        => Math.Abs((placed.Position - label.DefaultPosition).Dot(label.Along.Perp));

    private static List<Candidate> FindCandidates(PlanEvaluation.Chain[] chains, PlanEvaluation.Result evaluation)
    {
        var candidates = new List<Candidate>();
        if (evaluation.Details is not { Layout: { } layout } details)
        {
            return candidates;
        }
        LabelCandidate[] placed = ExpandPlaced(layout);
        int[] ranks = details.ChainRanks;
        for (int chain = 0; chain < chains.Length; chain++)
        {
            int chainRank = chain < ranks.Length ? ranks[chain] : chain;
            ChainFact fact = chains[chain].Fact;
            int[] orderedIndices = [.. Enumerable.Range(0, fact.Witnesses.Count).OrderBy(i => fact.Witnesses[i].AlongMm)];
            IEnumerable<string> supports = orderedIndices.Select(i => Format(fact.Witnesses[i].AlongMm) + ":" + fact.Witnesses[i].ReferenceKey);
            string geometry = string.Join(";", supports);
            for (int k = 0; k < fact.Witnesses.Count; k++)
            {
                WitnessFact witness = fact.Witnesses[k];
                if ((witness.Host == WitnessHost.Crossing
                        && (witness.ElementWeight < BoundaryWeight.Invisible
                            || (witness.AlongMm > fact.AlongMinMm && witness.AlongMm < fact.AlongMaxMm))
                        && fact.Witnesses.Any(other => other.HostId == witness.HostId && other.CrossesLine))
                    || FaceKeepRules.IsInnerFaceOfEdgeWall(fact.Witnesses, orderedIndices, k))
                {
                    continue;
                }
                BoundaryWeight weight = witness.ElementWeight;
                bool removable = weight.CanRemoveForTextLayout();
                if (!removable || !IsLowerPriorityEnd(chain, chainRank, witness.AlongMm, weight))
                {
                    continue;
                }
                string key = FormattableString.Invariant($"{fact.Dx:R}/{fact.Dy:R}/{fact.PerpMm:R}/{witness.AlongMm:R}/{witness.ReferenceKey}/{geometry}");
                candidates.Add(new(chain, k, weight, key));
            }
        }
        return [.. candidates.OrderByDescending(static candidate => candidate.Weight).ThenBy(static candidate => candidate.Key, StringComparer.Ordinal)];

        bool IsLowerPriorityEnd(int chain, int chainRank, double alongMm, BoundaryWeight weight)
        {
            for (int i = 0; i < layout.Labels.Length; i++)
            {
                LayoutLabel label = layout.Labels[i];
                double across = AcrossShift(label, placed[i]);
                if (label.ChainId != chainRank || across <= LabelLayoutConfig.GeometryTolerance)
                {
                    continue;
                }
                double midpoint = UnitManager.FootToMm(label.Origin.Dot(label.Along));
                double halfLength = UnitManager.FootToMm(label.Length) / 2;
                double endpointGap = Math.Abs(Math.Abs(alongMm - midpoint) - halfLength);
                double toleranceMm = UnitManager.FootToMm(LabelLayoutConfig.GeometryTolerance);
                if (endpointGap > toleranceMm)
                {
                    continue;
                }
                double oppositeAlong = 2 * midpoint - alongMm;
                foreach (WitnessFact opposite in chains[chain].Fact.Witnesses)
                {
                    BoundaryWeight oppositeWeight = opposite.ElementWeight;
                    double gap = Math.Abs(opposite.AlongMm - oppositeAlong);
                    if (gap <= toleranceMm && (int)weight > (int)oppositeWeight)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private static double MeasurePerpendicular((LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? capturedLayout)
    {
        if (capturedLayout is not { } layout)
        {
            return double.PositiveInfinity;
        }
        LabelCandidate[] final = ExpandPlaced(layout);
        double sum = 0;
        for (int i = 0; i < layout.Labels.Length; i++)
        {
            sum += AcrossShift(layout.Labels[i], final[i]);
        }
        return UnitManager.FootToMm(sum);
    }

    internal static int[] FilterShortAuxiliaryIndices(
        IReadOnlyList<WitnessFact> witnesses,
        Func<double, double> getLabelWidthFt,
        LabelPoint alongPoint,
        LabelPoint normalPoint,
        Action<WitnessFact, string>? onRemoved = null)
    {
        var kept = new List<int>(Enumerable.Range(0, witnesses.Count));
        bool changed;
        do
        {
            changed = false;
            if (kept.Count <= 2 || !kept.Any(i => IsAuxiliary(witnesses[i])))
            {
                break;
            }

            int[] order = [.. kept.OrderBy(i => witnesses[i].AlongMm)];

            var labels = new List<LayoutLabel>(order.Length - 1);
            for (int s = 0; s < order.Length - 1; s++)
            {
                double startMm = witnesses[order[s]].AlongMm;
                double endMm = witnesses[order[s + 1]].AlongMm;
                double lengthMm = Math.Max(0, endMm - startMm);
                double lengthFt = UnitManager.MmToFoot(lengthMm);
                double midMm = (startMm + endMm) * 0.5;
                LabelPoint origin = alongPoint * UnitManager.MmToFoot(midMm);
                int chars = Math.Max(1, ((long)Math.Round(lengthMm)).ToString(CultureInfo.InvariantCulture).Length);
                double widthFt = getLabelWidthFt(lengthFt);
                labels.Add(new LayoutLabel(
                    Id: s,
                    ChainId: 0,
                    Sequence: s,
                    Length: lengthFt,
                    Origin: origin,
                    DefaultPosition: origin,
                    Along: alongPoint,
                    Normal: normalPoint,
                    Width: widthFt,
                    Height: widthFt * 0.5,
                    BottomPad: 0,
                    ChainKey: string.Empty,
                    CharCount: chars));
            }

            LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);

            // Крайняя ось снимается раньше внутренних Auxiliary-стен: если за удаляемой крайней осью стоит крайняя Auxiliary-стена,
            // она занимает край цепочки и сохраняет обе свои грани.
            // У оси одна грань, поэтому снимается один индекс; ось всегда Auxiliary (ElementWeight).
            double firstSegmentMm = witnesses[order[1]].AlongMm - witnesses[order[0]].AlongMm;
            double lastSegmentMm = witnesses[order[^1]].AlongMm - witnesses[order[^2]].AlongMm;
            if (TryRemoveEdgeGrid(order[0], roles[0], firstSegmentMm)
                || TryRemoveEdgeGrid(order[^1], roles[^1], lastSegmentMm))
            {
                changed = true;
                continue;
            }

            for (int p = 1; p < order.Length - 1; p++)
            {
                WitnessFact witness = witnesses[order[p]];
                if (!IsAuxiliary(witness) || (roles[p - 1].IsFit && roles[p].IsFit))
                {
                    continue;
                }

                // Решает вес грани, а не элемента: грани Auxiliary одного элемента снимаются вместе,
                // поэтому они остаются, пока одна из них — край цепочки (удаляемые крайние оси уже сняты выше)
                // или пока внутренняя грань образует толщину стены с сохранённой не-Grid гранью.
                // Грани с другим весом не трогаются.
                bool sameEdgeHost = witness.Host != WitnessHost.Grid
                    && ((witnesses[order[0]].Host != WitnessHost.Grid && witnesses[order[0]].HostId == witness.HostId)
                        || (witnesses[order[^1]].Host != WitnessHost.Grid && witnesses[order[^1]].HostId == witness.HostId));
                if (sameEdgeHost || FaceKeepRules.IsInnerFaceOfEdgeWall(witnesses, order, order[p], allowInteriorNonAuxiliary: true))
                {
                    continue;
                }

                onRemoved?.Invoke(witness, "Auxiliary borders short segment");
                kept.RemoveAll(i => IsAuxiliaryOf(witness.HostId, i));
                changed = true;
                break;
            }
        } while (changed);

        return [.. kept];

        bool TryRemoveEdgeGrid(int edge, LabelRole role, double segmentMm)
        {
            if (witnesses[edge].Host != WitnessHost.Grid)
            {
                return false;
            }

            bool shortSegment = !role.IsFit;
            if (!shortSegment && segmentMm <= DimensionThresholds.EdgeGridSegmentMaxMm)
            {
                return false;
            }

            onRemoved?.Invoke(witnesses[edge], shortSegment
                ? "Auxiliary borders short segment"
                : $"Auxiliary borders segment above {DimensionThresholds.EdgeGridSegmentMaxMm.ToString("0", CultureInfo.InvariantCulture)} mm");
            kept.Remove(edge);
            return true;
        }

        bool IsAuxiliaryOf(long hostId, int index) => witnesses[index].HostId == hostId && IsAuxiliary(witnesses[index]);
    }

    // Снятая крайняя грань укорачивает линию так же, как TrimToRetainedReferences при создании, чтобы планировка видела реальную длину.
    // shortcut: EnteredRooms не пересчитываются (нужны контуры помещений), если подсчёт по помещениям начнёт врать — пересчитать здесь.
    internal static DimLine TrimToKeptWitnesses(DimLine line, XYZ along, IReadOnlyList<WitnessFact> witnesses, int[] kept)
    {
        double allMin = witnesses.Min(static witness => witness.AlongMm);
        double allMax = witnesses.Max(static witness => witness.AlongMm);
        double keptMin = kept.Min(i => witnesses[i].AlongMm);
        double keptMax = kept.Max(i => witnesses[i].AlongMm);
        double sign = line.Direction.DotProduct(along) < 0 ? -1 : 1;
        double start = keptMin - allMin > DimensionThresholds.CornerJoinMm ? keptMin - DimensionChainRequests.TrimTailMm : double.NegativeInfinity;
        double end = allMax - keptMax > DimensionThresholds.CornerJoinMm ? keptMax + DimensionChainRequests.TrimTailMm : double.PositiveInfinity;
        double lineStart = UnitManager.MmToFoot(sign > 0 ? start : -end);
        double lineEnd = UnitManager.MmToFoot(sign > 0 ? end : -start);
        return line with { AlongMin = Math.Max(line.AlongMin, lineStart), AlongMax = Math.Min(line.AlongMax, lineEnd) };
    }

    private static bool IsAuxiliary(WitnessFact witness) => witness.ElementWeight == BoundaryWeight.Auxiliary;

    private static string Format(double value) => value.ToString("0.#########", CultureInfo.InvariantCulture);
}
