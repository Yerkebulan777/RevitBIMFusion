using AutoDimensionModule.Services;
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
    internal string ReferenceKey { get; init; } = string.Empty;
    internal bool CrossesLine { get; init; }
    internal bool IsCorner { get; init; }
    internal double ThicknessMm { get; init; }
    internal BoundaryWeight Weight { get; init; } = BoundaryWeight.Invisible;

    // Ось Grid считается весом Auxiliary.
    internal BoundaryWeight ElementWeight => Host == WitnessHost.Grid ? BoundaryWeight.Auxiliary : Weight.NormalizeUnknown();
}

internal sealed record ChainFact(
    long DimensionId,
    bool IsPerimeter,
    double Dx,
    double Dy,
    double PerpMm,
    IReadOnlyList<WitnessFact> Witnesses,
    int FrontGapMm,
    int TraceId = 0,
    DimLineScore? Score = null)
{
    internal int ShiftScore { get; init; }

    internal IReadOnlyList<long> RoomIds { get; init; } = [];

    internal IReadOnlyList<long> ElementIds { get; init; } = [];

    internal double AlongMinMm => Witnesses.Count == 0 ? 0 : Witnesses.Min(static witness => witness.AlongMm);

    internal double AlongMaxMm => Witnesses.Count == 0 ? 0 : Witnesses.Max(static witness => witness.AlongMm);

    internal double LengthMm => AlongMaxMm - AlongMinMm;
}

internal enum DuplicateKind
{
    Full,
    Opening,
    Partial,
}

internal static class DimensionAnalysis
{
    internal const double ParallelSin = 0.00175;

    internal static double MaxCandidatePerpMm(bool shareRoom, bool sharePerpendicularWall = false)
        => shareRoom ? DimensionThresholds.MergeMaxPerpMm * 2
            : sharePerpendicularWall ? DimensionThresholds.RoundMm(DimensionThresholds.MergeMaxPerpMm * 1.5)
            : DimensionThresholds.MergeMaxPerpMm;

    internal static bool ShareRoom(ChainFact first, ChainFact second)
    {
        for (int i = 0; i < first.RoomIds.Count; i++)
        {
            if (second.RoomIds.Contains(first.RoomIds[i]))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ShareElement(ChainFact first, ChainFact second)
        => Elements(first).Intersect(Elements(second)).Any();

    private static IEnumerable<long> Elements(ChainFact chain)
        => chain.ElementIds.Concat(chain.Witnesses.Select(static witness => witness.HostId)).Where(static id => id != 0);

    internal static bool ShareRoom(DimLine first, DimLine second)
    {
        for (int i = 0; i < first.Rooms.Count; i++)
        {
            if (HasRoom(second, ElementIdHelper.GetRaw(first.Rooms[i].Id)))
            {
                return true;
            }
        }

        for (int i = 0; i < first.EnteredRooms.Count; i++)
        {
            if (HasRoom(second, ElementIdHelper.GetRaw(first.EnteredRooms[i].Id)))
            {
                return true;
            }
        }

        return false;

        static bool HasRoom(DimLine line, long id)
        {
            for (int i = 0; i < line.Rooms.Count; i++)
            {
                if (ElementIdHelper.GetRaw(line.Rooms[i].Id) == id)
                {
                    return true;
                }
            }

            for (int i = 0; i < line.EnteredRooms.Count; i++)
            {
                if (ElementIdHelper.GetRaw(line.EnteredRooms[i].Id) == id)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal static double MaxMergePerpMm(DimLine first, DimLine second, ILookup<long, PlanWallAxes.Axis> own)
        => ShareRoom(first, second)
            ? MaxCandidatePerpMm(shareRoom: true)
            : MaxCandidatePerpMm(shareRoom: false, SharePerpendicularWall(first, second, own));

    internal static bool SharePerpendicularWall(DimLine first, DimLine second, ILookup<long, PlanWallAxes.Axis> own)
    {
        HashSet<long> other = second.BoundaryRawIds;
        return first.BoundaryRawIds.Any(id => other.Contains(id) && own.Contains(id)
            && own[id].All(axis => VectorHelper.IsPerpendicular(first.Direction, axis.Direction)
                && VectorHelper.IsPerpendicular(second.Direction, axis.Direction)));
    }

    internal static int[] PlacementOrder(IReadOnlyList<ChainFact> chains)
        => [.. Enumerable.Range(0, chains.Count).OrderBy(i => chains[i].Score?.Total ?? 0)];

    internal static bool AreNeighboringChains(ChainFact chain, ChainFact other)
        => Math.Abs(chain.PerpMm - other.PerpMm) <= MaxCandidatePerpMm(ShareRoom(chain, other))
            && IsParallel(chain, other)
            && CalculateAlongOverlapMm(chain, other) > DimensionThresholds.CornerJoinMm;

    internal static (int Count, DuplicateKind Kind)? FindDuplicateWitnesses(ChainFact chain, ChainFact other)
    {
        int own = 0;
        int shared = 0;
        bool opening = true;
        for (int k = 0; k < chain.Witnesses.Count; k++)
        {
            own++;
            if (FindDuplicateIndex(chain, k, other) < 0)
            {
                continue;
            }

            shared++;
            opening &= chain.Witnesses[k].Host == WitnessHost.Along;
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

    // Соседние грани цепочки ближе maxGapMm (в целых мм, как в SelectUsableFaces): сегмент короче порога (вплоть до 0 мм).
    // Две стороны одной стены (зазор = её толщина) — настоящий сегмент, как в SelectUsableFaces.
    internal static bool HasNearWitnesses(ChainFact chain, double maxGapMm)
    {
        WitnessFact[] ordered = [.. chain.Witnesses.OrderBy(static witness => witness.AlongMm)];
        return ordered.Skip(1).Where((witness, i) =>
        {
            WitnessFact previous = ordered[i];
            double gap = witness.AlongMm - previous.AlongMm;
            bool wallSides = witness.HostId != 0 && witness.HostId == previous.HostId
                && DimensionThresholds.IsWallSideGap(gap, Math.Max(witness.ThicknessMm, previous.ThicknessMm));
            return !wallSides && DimensionThresholds.RoundMm(gap) < maxGapMm;
        }).Any();
    }

    internal static int FindDuplicateIndex(ChainFact chain, int witness, ChainFact other)
        => FaceDuplicates.FindMatch(chain.Witnesses, witness, other.Witnesses);

    private static WitnessFact? FindWitnessAt(ChainFact chain, double alongMm)
    {
        foreach (WitnessFact witness in chain.Witnesses)
        {
            if (Math.Abs(witness.AlongMm - alongMm) <= DimensionThresholds.FaceMatchMm)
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
