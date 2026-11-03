using System.Globalization;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PlanGridRemoval
{
    internal sealed record Result(PlanEvaluation.Chain[] Chains, int[][] References, ChainFact[] Required, PlanEvaluation Evaluation, PlanKey Key, double PerpendicularMm, int Layouts);
    private sealed record Candidate(int Chain, int Reference, string Key);

    internal static Result Run(PlanEvaluation.Chain[] original, Func<ChainFact, LabelMetrics, LabelPoint, List<LayoutLabel>> prepareLabels,
        Func<int, int[], IReadOnlyList<PlanEvaluation.Chain>, PlanEvaluation.Chain?> prepareChain, Action<string>? log = null)
    {
        int[] all = [.. Enumerable.Range(0, original.Length)];
        int[] axes = new int[original.Length];
        PlanEvaluation.Chain[] chains = [.. original];
        int[][] references = [.. original.Select(static chain => Enumerable.Range(0, chain.Fact.Witnesses.Count).ToArray())];
        ChainFact[] required = [.. original.Select(static chain => chain.Fact)];
        var evaluation = new PlanEvaluation(chains, prepareLabels) { CaptureLayout = true };
        PlanKey key = evaluation.EvaluatePlan(all, axes, layout: true);
        double perpendicular = MeasurePerpendicular(evaluation);
        int layouts = evaluation.LayoutEvaluations;
        bool changed;
        do
        {
            changed = false;
            foreach (Candidate candidate in FindCandidates(chains, evaluation))
            {
                WitnessFact grid = chains[candidate.Chain].Fact.Witnesses[candidate.Reference];
                string reason = "less than two references";
                double nextPerpendicular = perpendicular;
                PlanKey nextKey = key;
                if (references[candidate.Chain].Length > 2)
                {
                    int[] kept = [.. references[candidate.Chain].Where((_, i) => i != candidate.Reference)];
                    PlanEvaluation.Chain? prepared = prepareChain(candidate.Chain, kept, chains);
                    if (prepared is not null && prepared.Fact.Witnesses.Count >= 2 && prepared.Fact.Witnesses.SequenceEqual(kept.Select(i => original[candidate.Chain].Fact.Witnesses[i])))
                    {
                        PlanEvaluation.Chain[] trial = [.. chains];
                        trial[candidate.Chain] = prepared;
                        ChainFact[] nextRequired = [.. required];
                        nextRequired[candidate.Chain] = original[candidate.Chain].Fact with
                        {
                            Witnesses = [.. kept.Select(i => original[candidate.Chain].Fact.Witnesses[i])],
                            Labels = [],
                        };
                        var next = new PlanEvaluation(trial, prepareLabels, original) { CaptureLayout = true };
                        nextKey = next.EvaluatePlan(all, axes, layout: true);
                        layouts += next.LayoutEvaluations;
                        nextPerpendicular = MeasurePerpendicular(next);
                        reason = GetRejection(next, nextKey, key, perpendicular, nextPerpendicular, nextRequired, trial);
                        if (reason.Length == 0)
                        {
                            chains = trial;
                            references[candidate.Chain] = kept;
                            required = nextRequired;
                            evaluation = next;
                            key = nextKey;
                            changed = true;
                        }
                    }
                    else
                    {
                        reason = "unusable geometry or references";
                    }
                }
                string outcome = changed ? "removed" : "kept " + reason;
                log?.Invoke($"#{chains[candidate.Chain].Fact.TraceId} plan Grid {grid.HostId}: {outcome}; across {Format(perpendicular)} -> {Format(nextPerpendicular)} mm; U{nextKey.U} C{nextKey.C}");
                if (changed)
                {
                    perpendicular = nextPerpendicular;
                    break;
                }
            }
        } while (changed);
        return new(chains, references, required, evaluation, key, perpendicular, layouts);
    }

    private static string GetRejection(PlanEvaluation trial, PlanKey next, PlanKey before, double perpendicular, double nextPerpendicular,
        ChainFact[] required, PlanEvaluation.Chain[] chains)
    {
        if (trial.TruncatedLayouts > 0 || trial.LastLayout is null || double.IsNaN(nextPerpendicular) || double.IsInfinity(nextPerpendicular))
        {
            return "incomplete layout";
        }
        if (next.U > before.U || next.C > before.C)
        {
            return "text quality";
        }
        if (next.HasDepthViolation || next.X > before.X || next.D < before.D)
        {
            return "geometry";
        }
        ChainFact[] actual = [.. chains.Select(static chain => chain.Fact)];
        if (PlanVerification.VerifyMeasurements(required, actual, unread: 0).MustRollback)
        {
            return "required measurements";
        }
        double toleranceMm = UnitManager.FootToMm(LabelLayoutConfig.GeometryTolerance);
        return nextPerpendicular + toleranceMm < perpendicular ? string.Empty : "no across improvement";
    }

    private static List<Candidate> FindCandidates(PlanEvaluation.Chain[] chains, PlanEvaluation evaluation)
    {
        var candidates = new List<Candidate>();
        if (evaluation.LastLayout is not { } layout || layout.Result.Truncated)
        {
            return candidates;
        }
        LabelCandidate[] defaults = [.. layout.Labels.Select(LabelCandidates.CreateDefaultCandidate)];
        LabelCandidate[] placed = LabelForecast.BuildCandidates(layout.Result.Plans, defaults);
        for (int chain = 0; chain < chains.Length; chain++)
        {
            ChainFact fact = chains[chain].Fact;
            for (int k = 0; k < fact.Witnesses.Count; k++)
            {
                WitnessFact witness = fact.Witnesses[k];
                if (witness.Host != WitnessHost.Grid || !HasMovedNeighbor(chain, witness.AlongMm))
                {
                    continue;
                }
                string geometry = string.Join(";", fact.Witnesses.OrderBy(static w => w.AlongMm).Select(static w => Format(w.AlongMm) + ":" + w.ReferenceKey));
                string key = FormattableString.Invariant($"{fact.Dx:R}/{fact.Dy:R}/{fact.PerpMm:R}/{witness.AlongMm:R}/{witness.ReferenceKey}/{geometry}");
                candidates.Add(new(chain, k, key));
            }
        }
        return [.. candidates.OrderBy(static candidate => candidate.Key, StringComparer.Ordinal)];

        bool HasMovedNeighbor(int chain, double alongMm)
        {
            for (int i = 0; i < layout.Labels.Length; i++)
            {
                LayoutLabel label = layout.Labels[i];
                double across = Math.Abs((placed[i].Position - label.DefaultPosition).Dot(label.Along.Perp));
                if (label.ChainId != chain || across <= LabelLayoutConfig.GeometryTolerance)
                {
                    continue;
                }
                double midpoint = UnitManager.FootToMm(label.Origin.Dot(label.Along));
                double halfLength = UnitManager.FootToMm(label.Length) / 2;
                double endpointGap = Math.Abs(Math.Abs(alongMm - midpoint) - halfLength);
                if (endpointGap <= UnitManager.FootToMm(LabelLayoutConfig.GeometryTolerance))
                {
                    return true;
                }
            }
            return false;
        }
    }

    private static double MeasurePerpendicular(PlanEvaluation evaluation)
    {
        if (evaluation.LastLayout is not { } layout)
        {
            return double.PositiveInfinity;
        }
        LabelCandidate[] defaults = [.. layout.Labels.Select(LabelCandidates.CreateDefaultCandidate)];
        LabelCandidate[] final = LabelForecast.BuildCandidates(layout.Result.Plans, defaults);
        double sum = 0;
        for (int i = 0; i < layout.Labels.Length; i++)
        {
            LayoutLabel label = layout.Labels[i];
            sum += Math.Abs((final[i].Position - label.DefaultPosition).Dot(label.Along.Perp));
        }
        return UnitManager.FootToMm(sum);
    }

    private static string Format(double value) => value.ToString("0.#########", CultureInfo.InvariantCulture);
}