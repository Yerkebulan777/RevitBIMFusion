using AutoDimensionModule.Services.TextLayout;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal enum WitnessHost
{
    Crossing,
    Along,
    Grid,
    Other,
}

internal readonly record struct WitnessFact(double AlongMm, double PerpMinMm, double PerpMaxMm, long HostId, WitnessHost Host)
{
    internal bool CrossesLine { get; init; }
    internal bool IsCorner { get; init; }

    internal bool ContainsPerpendicularPosition(double perpMm)
        => PerpMinMm - DimensionThresholds.CornerJoinMm <= perpMm && perpMm <= PerpMaxMm + DimensionThresholds.CornerJoinMm;
}

internal readonly record struct LabelFact(double WidthMm, double HeightMm, bool Unresolved, int Collisions = 0)
{
    internal LabelCandidate? Placement { get; init; }
    internal int ObstacleConflicts { get; init; }
    internal int RejectedByObstacle { get; init; }
    internal int RejectedByPlaced { get; init; }

    internal double PositionMismatchMm { get; init; }
    internal bool PositionUnread { get; init; }

    internal static LabelFact FromLayout(
        LabelCandidate snapshot,
        LabelCandidate? chosen,
        bool applied,
        int collisions,
        int rejectedByObstacle = 0,
        int rejectedByPlaced = 0,
        double positionMismatchMm = 0,
        bool positionUnread = false)
    {
        LabelCandidate actual = applied && chosen is not null ? chosen : snapshot;
        return new LabelFact(
            UnitManager.FootToMm(actual.Frame.HalfWidth * 2),
            UnitManager.FootToMm(actual.Frame.HalfHeight * 2),
            !applied || chosen is null,
            collisions)
        {
            Placement = actual,
            RejectedByObstacle = rejectedByObstacle,
            RejectedByPlaced = rejectedByPlaced,
            PositionMismatchMm = positionMismatchMm,
            PositionUnread = positionUnread,
        };
    }
}

internal sealed record ChainFact(
    long DimensionId,
    bool IsPerimeter,
    double Dx,
    double Dy,
    double PerpMm,
    IReadOnlyList<WitnessFact> Witnesses,
    IReadOnlyList<LabelFact> Labels,
    int FrontGapMm,
    string Room,
    double RoomAreaM2,
    int TraceId = 0,
    DimLineScore? Score = null)
{
    internal BoundaryWeight Weight { get; init; } = BoundaryWeight.Auxiliary;

    internal int RoomCount { get; init; } = IsPerimeter ? 0 : 1;

    internal double AlongMinMm => Witnesses.Count == 0 ? 0 : Witnesses.Min(static witness => witness.AlongMm);

    internal double AlongMaxMm => Witnesses.Count == 0 ? 0 : Witnesses.Max(static witness => witness.AlongMm);

    internal double LengthMm => AlongMaxMm - AlongMinMm;

    internal int UnresolvedCount => Labels.Count(static label => label.Unresolved);

    internal double Density => LengthMm <= 0 ? 0 : Labels.Sum(static label => label.WidthMm) / LengthMm;

    internal int MaxRow => Labels.Count == 0 ? 0 : Labels.Max(static label => label.Placement?.Row ?? 0);

    internal double MaxLabelHeightMm => Labels.Count == 0 ? 0 : Labels.Max(static label => label.HeightMm);

    internal double RequiredGapMm => (MaxRow * 1.5 * MaxLabelHeightMm) + MaxLabelHeightMm;

    internal double GapShortfallMm
        => FrontGapMm == int.MaxValue ? 0 : Math.Max(0, RequiredGapMm - FrontGapMm);

    internal int RejectedByObstacle => Labels.Sum(static label => label.RejectedByObstacle);

    internal int RejectedByPlaced => Labels.Sum(static label => label.RejectedByPlaced);

    internal int PositionMismatchCount => Labels.Count(static label => label.PositionMismatchMm > 0);

    internal double MaxPositionMismatchMm => Labels.Count == 0 ? 0 : Labels.Max(static label => label.PositionMismatchMm);

    internal int PositionUnreadCount => Labels.Count(static label => label.PositionUnread);
}

internal enum DuplicateKind
{
    Full,
    Opening,
    Partial,
}

internal readonly record struct ChainDuplicate(long PartnerId, bool PartnerIsPerimeter, int Witnesses, DuplicateKind Kind, bool Yields);

internal enum DuplicateCause
{
    None,
    NotNeighbour,
    OwnerNotLanded,
    Protected,
    NoOwner,
}

internal readonly record struct DuplicateCauseFact(
    long PartnerId,
    bool PartnerIsPerimeter,
    DuplicateKind Kind,
    DuplicateCause Cause,
    int Witnesses,
    double PerpMm);

internal sealed record BandFact(
    string Room,
    string Direction,
    int Chains,
    int MaxOverlap,
    int Axes,
    int SharedAxes,
    int TextChains,
    int Rows,
    int Unresolved,
    int WitnessCrossings,
    int GapShortfall,
    int MinGapMm)
{
    internal int Severity => (Unresolved * 100)
        + (TextChains * 10)
        + (SharedAxes * 5)
        + WitnessCrossings
        + GapShortfall;
}

internal sealed record ChainVerdict(
    ChainFact Chain,
    double Density,
    int RowsUsed,
    int DimensionCrossings,
    int WitnessCrossings,
    int Tight,
    IReadOnlyList<ChainDuplicate> Duplicates)
{
    internal bool HasIssue => DimensionAnalysis.BuildRecommendations(this).Count > 0;

    internal bool HeavyLayout => Chain.Labels.Any(static label => label.Collisions >= DimensionAnalysis.HeavyCollisions);

    internal IReadOnlyList<DuplicateCauseFact> DiagnosticDuplicates { get; init; } = [];

    internal double GapShortfallMm { get; init; }

    internal int FrameConflicts { get; init; }

    internal int LeaderConflicts { get; init; }
}

internal static class DimensionAnalysis
{
    internal const double AdjacentPerpMm = 3000;

    internal const int HeavyCollisions = 16;

    private const double ParallelSin = 0.00175;

    internal static List<ChainVerdict> Analyze(IReadOnlyList<ChainFact> chains)
    {
        double[] density = [.. chains.Select(static chain => chain.Density)];
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners(chains);
        var verdicts = new List<ChainVerdict>(chains.Count);
        for (int i = 0; i < chains.Count; i++)
        {
            ChainFact chain = chains[i];
            int dimensionCrossings = 0;
            int witnessCrossings = 0;
            (int frameConflicts, int leaderConflicts) = CountTextConflicts(chain, chain);
            var duplicates = new List<ChainDuplicate>();
            var diagnostics = new List<DuplicateCauseFact>();
            for (int j = 0; j < chains.Count; j++)
            {
                if (j == i)
                {
                    continue;
                }

                ChainFact other = chains[j];
                (int otherFrames, int otherLeaders) = CountTextConflicts(chain, other);
                frameConflicts += otherFrames;
                leaderConflicts += otherLeaders;
                bool parallel = IsParallel(chain, other);
                witnessCrossings += CountWitnessCrossings(chain, other, parallel);
                if (!parallel)
                {
                    dimensionCrossings += SegmentsCross(GetDimensionSegment(chain), GetDimensionSegment(other)) ? 1 : 0;
                    continue;
                }

                if (CalculateAlongOverlapMm(chain, other) <= DimensionThresholds.CornerJoinMm)
                {
                    continue;
                }

                if (FindDuplicateWitnesses(chain, other) is (int count, DuplicateKind kind))
                {
                    bool neighbour = AreNeighboringChains(chain, other);
                    bool yields = neighbour && owners[i].Any(owner => owner?.Chain == j);
                    if (neighbour)
                    {
                        duplicates.Add(new ChainDuplicate(other.DimensionId, other.IsPerimeter, count, kind, yields));
                    }

                    DuplicateCause cause = !neighbour
                        ? DuplicateCause.NotNeighbour
                        : IsProtected(chain, other)
                            ? DuplicateCause.Protected
                            : yields || owners[j].Any(owner => owner?.Chain == i)
                                ? DuplicateCause.OwnerNotLanded
                                : DuplicateCause.NoOwner;
                    diagnostics.Add(new DuplicateCauseFact(
                        other.DimensionId,
                        other.IsPerimeter,
                        kind,
                        cause,
                        count,
                        Math.Abs(chain.PerpMm - other.PerpMm)));
                }
            }

            verdicts.Add(new ChainVerdict(
                chain,
                density[i],
                chain.MaxRow,
                dimensionCrossings,
                witnessCrossings,
                frameConflicts + leaderConflicts,
                duplicates)
            {
                DiagnosticDuplicates = diagnostics,
                GapShortfallMm = chain.GapShortfallMm,
                FrameConflicts = frameConflicts,
                LeaderConflicts = leaderConflicts,
            });
        }

        return verdicts;
    }

    internal static List<BandFact> BuildBands(IReadOnlyList<ChainVerdict> verdicts)
    {
        var bands = new List<BandFact>();
        foreach (var group in verdicts.GroupBy(static verdict => (verdict.Chain.Room, GetDirectionLabel(verdict.Chain))))
        {
            List<ChainVerdict> chains = [.. group];
            int maxOverlap = CountMaxOverlappingChains(chains);
            int axes = chains.Select(static verdict => (int)Math.Round(verdict.Chain.PerpMm)).Distinct().Count();
            int sharedAxes = CountSharedAxes(chains);
            int minGap = chains.Min(static verdict => verdict.Chain.FrontGapMm);
            bands.Add(new BandFact(
                group.Key.Room,
                group.Key.Item2,
                chains.Count,
                maxOverlap,
                axes,
                sharedAxes,
                chains.Count(static verdict => verdict.Tight > 0),
                chains.Max(static verdict => verdict.RowsUsed),
                chains.Sum(static verdict => verdict.Chain.UnresolvedCount),
                chains.Sum(static verdict => verdict.WitnessCrossings),
                chains.Count(static verdict => verdict.GapShortfallMm > 0),
                minGap));
        }

        return [.. bands
            .OrderByDescending(static band => band.Severity)
            .ThenBy(static band => band.Room, StringComparer.Ordinal)
            .ThenBy(static band => band.Direction, StringComparer.Ordinal)];
    }

    private static string GetDirectionLabel(ChainFact chain)
    {
        double alongX = Math.Abs(chain.Dx);
        double alongY = Math.Abs(chain.Dy);
        if (Math.Min(alongX, alongY) < 1e-6)
        {
            return alongX > alongY ? "H" : "V";
        }

        return "наклон";
    }

    private static int CountMaxOverlappingChains(IReadOnlyList<ChainVerdict> chains)
    {
        var events = new List<(double At, int Delta)>(chains.Count * 2);
        foreach (ChainVerdict verdict in chains)
        {
            events.Add((verdict.Chain.AlongMinMm, 1));
            events.Add((verdict.Chain.AlongMaxMm, -1));
        }

        events.Sort(static (left, right) => left.At != right.At ? left.At.CompareTo(right.At) : left.Delta.CompareTo(right.Delta));
        int current = 0;
        int maximum = 0;
        foreach (var (_, delta) in events)
        {
            current += delta;
            maximum = Math.Max(maximum, current);
        }

        return maximum;
    }

    private static int CountSharedAxes(IReadOnlyList<ChainVerdict> chains)
    {
        int count = 0;
        for (int i = 0; i < chains.Count; i++)
        {
            for (int j = i + 1; j < chains.Count; j++)
            {
                ChainFact left = chains[i].Chain;
                ChainFact right = chains[j].Chain;
                if (Math.Abs(left.PerpMm - right.PerpMm) <= 50
                    && IsParallel(left, right)
                    && CalculateAlongOverlapMm(left, right) > DimensionThresholds.CornerJoinMm)
                {
                    count++;
                }
            }
        }

        return count;
    }

    internal static List<string> BuildRecommendations(ChainVerdict verdict)
    {
        var parts = new List<string>();
        foreach (ChainDuplicate duplicate in verdict.Duplicates.Where(static duplicate => duplicate.Yields))
        {
            parts.Add(duplicate.Kind == DuplicateKind.Full
                ? "убрать дубли: цепочка " + duplicate.PartnerId
                : "убрать привязок: " + duplicate.Witnesses + ", дубль " + duplicate.PartnerId);
        }

        if (verdict.Tight > 0)
        {
            parts.Add("пересечения текста / выносок: " + verdict.Tight);
        }

        int obstacles = verdict.Chain.Labels.Sum(static label => label.ObstacleConflicts);
        if (obstacles > 0)
        {
            parts.Add("текст × препятствие " + obstacles);
        }

        int unresolved = verdict.Chain.UnresolvedCount;
        if (unresolved > 0)
        {
            parts.Add("не разложено " + unresolved);
        }

        return parts;
    }

    internal static int CountLabelConflicts(IEnumerable<ChainFact> chains)
    {
        LabelFact[] labels = [.. chains.SelectMany(static chain => chain.Labels).Where(static label => label.Placement is not null)];
        return LabelGeometry.CountConflicts([.. labels.Select(static label => label.Placement!)], (i, _) => labels[i].ObstacleConflicts);
    }

    private static (int Frames, int Leaders) CountTextConflicts(ChainFact chain, ChainFact other)
    {
        int frames = 0;
        int leaders = 0;
        for (int i = 0; i < chain.Labels.Count; i++)
        {
            if (chain.Labels[i].Placement is not { } first)
            {
                continue;
            }

            for (int j = ReferenceEquals(chain, other) ? i + 1 : 0; j < other.Labels.Count; j++)
            {
                if (other.Labels[j].Placement is not { } second || !LabelGeometry.Conflicts(first, second))
                {
                    continue;
                }

                if (first.Frame.Intersects(second.Frame))
                {
                    frames++;
                }
                else
                {
                    leaders++;
                }
            }
        }

        return (frames, leaders);
    }

    private static bool IsProtected(ChainFact chain, ChainFact other)
        => chain.Weight == BoundaryWeight.Insulation && (chain.RoomCount == 0 || chain.RoomCount < other.RoomCount);

    internal static double KeepShare(int gapMm, double density, int otherGapMm, double otherDensity)
    {
        bool fits = density <= 1;
        if (fits != otherDensity <= 1)
        {
            return fits ? 1 : -1;
        }

        return (CalculateRelativeDifference(DimLineScore.ClampWallGapMm(gapMm), DimLineScore.ClampWallGapMm(otherGapMm)) + CalculateRelativeDifference(otherDensity, density)) / 2;
    }

    internal static bool HasLowerPriority(ChainFact chain, double density, ChainFact other, double otherDensity)
    {
        if (chain.Weight != other.Weight)
        {
            return chain.Weight > other.Weight;
        }

        double keep = KeepShare(chain.FrontGapMm, density, other.FrontGapMm, otherDensity);
        return keep < 0 || (keep == 0 && chain.DimensionId > other.DimensionId);
    }

    internal static bool AreNeighboringChains(ChainFact chain, ChainFact other)
        => Math.Abs(chain.PerpMm - other.PerpMm) <= AdjacentPerpMm
            && IsParallel(chain, other)
            && CalculateAlongOverlapMm(chain, other) > DimensionThresholds.CornerJoinMm;

    internal static bool AreNeighboringChains(DimLine chain, DimLine other)
    {
        if (!SegmentMergePredicate.AreParallel(chain.Direction, other.Direction, ParallelSin))
        {
            return false;
        }

        var projected = other.ProjectInto(chain);
        double perpMm = UnitManager.FootToMm(Math.Abs(chain.PerpOffset - projected.PerpOffset));
        double overlapMm = UnitManager.FootToMm(Math.Min(chain.AlongMax, projected.AlongMax))
            - UnitManager.FootToMm(Math.Max(chain.AlongMin, projected.AlongMin));
        return perpMm <= AdjacentPerpMm && overlapMm > DimensionThresholds.CornerJoinMm;
    }

    internal static bool CrossesBoth(WitnessFact witness, ChainFact chain, ChainFact other)
        => witness.ContainsPerpendicularPosition(chain.PerpMm) && witness.ContainsPerpendicularPosition(other.PerpMm);

    internal static double CalculateRelativeDifference(double value, double other)
    {
        double max = Math.Max(value, other);
        return max <= 0 ? 0 : (value - other) / max;
    }

    internal static (int Count, DuplicateKind Kind)? FindDuplicateWitnesses(ChainFact chain, ChainFact other)
    {
        int own = 0;
        int shared = 0;
        bool opening = true;
        foreach (WitnessFact witness in chain.Witnesses)
        {
            bool sharedWitness = HasWitness(other, witness.AlongMm, witness.HostId);
            if (witness.CrossesLine || (sharedWitness && CrossesBoth(witness, chain, other)))
            {
                continue;
            }

            own++;
            if (!sharedWitness)
            {
                continue;
            }

            shared++;
            opening &= witness.Host == WitnessHost.Along;
        }

        if (shared == 0)
        {
            return null;
        }

        return (shared, opening ? DuplicateKind.Opening : shared == own ? DuplicateKind.Full : DuplicateKind.Partial);
    }

    internal static bool IsEnd(ChainFact chain, WitnessFact witness) => IsEnd(witness, chain.AlongMinMm, chain.AlongMaxMm);

    internal static bool IsEnd(WitnessFact witness, double alongMinMm, double alongMaxMm)
        => witness.AlongMm - alongMinMm <= DimensionThresholds.CornerJoinMm || alongMaxMm - witness.AlongMm <= DimensionThresholds.CornerJoinMm;

    private static bool HasWitness(ChainFact chain, double alongMm, long hostId) => FindWitnessIndex(chain, alongMm, hostId) >= 0;

    internal static int FindWitnessIndex(ChainFact chain, double alongMm, long hostId)
    {
        for (int k = 0; k < chain.Witnesses.Count; k++)
        {
            WitnessFact witness = chain.Witnesses[k];
            if (witness.HostId == hostId && Math.Abs(witness.AlongMm - alongMm) <= DimensionThresholds.CornerJoinMm)
            {
                return k;
            }
        }

        return -1;
    }

    private static WitnessFact? FindWitnessAt(ChainFact chain, double alongMm)
    {
        foreach (WitnessFact witness in chain.Witnesses)
        {
            if (Math.Abs(witness.AlongMm - alongMm) <= DimensionThresholds.CornerJoinMm)
            {
                return witness;
            }
        }

        return null;
    }

    internal static int CountWitnessCrossings(ChainFact chain, ChainFact other, bool parallel)
    {
        if (chain.Witnesses.Count < 2)
        {
            return 0;
        }

        ((double X, double Y) Start, (double X, double Y) End) segment = GetDimensionSegment(chain);
        int crossings = 0;
        foreach (WitnessFact witness in other.Witnesses)
        {
            if (parallel && FindWitnessAt(chain, witness.AlongMm) is not null)
            {
                continue;
            }

            double end = Math.Min(Math.Max(other.PerpMm, witness.PerpMinMm), witness.PerpMaxMm);
            if (Math.Abs(end - other.PerpMm) > DimensionThresholds.CornerJoinMm
                && SegmentsCross(segment, (GetPointAt(other, witness.AlongMm, other.PerpMm), GetPointAt(other, witness.AlongMm, end))))
            {
                crossings++;
            }
        }

        return crossings;
    }

    internal static bool IsParallel(ChainFact chain, ChainFact other)
        => Math.Abs((chain.Dx * other.Dy) - (chain.Dy * other.Dx)) < ParallelSin;

    private static double CalculateAlongOverlapMm(ChainFact chain, ChainFact other)
        => Math.Min(chain.AlongMaxMm, other.AlongMaxMm) - Math.Max(chain.AlongMinMm, other.AlongMinMm);

    private static ((double X, double Y) Start, (double X, double Y) End) GetDimensionSegment(ChainFact chain)
        => (GetPointAt(chain, chain.AlongMinMm, chain.PerpMm), GetPointAt(chain, chain.AlongMaxMm, chain.PerpMm));

    private static (double X, double Y) GetPointAt(ChainFact chain, double along, double perp)
        => ((along * chain.Dx) - (perp * chain.Dy), (along * chain.Dy) + (perp * chain.Dx));

    private static bool SegmentsCross(
        ((double X, double Y) Start, (double X, double Y) End) first,
        ((double X, double Y) Start, (double X, double Y) End) second)
    {
        double rx = first.End.X - first.Start.X;
        double ry = first.End.Y - first.Start.Y;
        double sx = second.End.X - second.Start.X;
        double sy = second.End.Y - second.Start.Y;
        double firstLength = Math.Sqrt((rx * rx) + (ry * ry));
        double secondLength = Math.Sqrt((sx * sx) + (sy * sy));
        double denominator = (rx * sy) - (ry * sx);
        if (firstLength <= DimensionThresholds.CornerJoinMm || secondLength <= DimensionThresholds.CornerJoinMm || Math.Abs(denominator) < 1e-9 * firstLength * secondLength)
        {
            return false;
        }

        double qx = second.Start.X - first.Start.X;
        double qy = second.Start.Y - first.Start.Y;
        double t = ((qx * sy) - (qy * sx)) / denominator;
        double u = ((qx * ry) - (qy * rx)) / denominator;
        double firstPad = DimensionThresholds.CornerJoinMm / firstLength;
        double secondPad = DimensionThresholds.CornerJoinMm / secondLength;
        return t > firstPad && t < 1 - firstPad && u > secondPad && u < 1 - secondPad;
    }
}
