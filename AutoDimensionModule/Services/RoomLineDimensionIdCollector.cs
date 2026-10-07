using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// BoundId, пробник угла и Outline-полоса.
internal static class RoomLineDimensionIdCollector
{
    private static double PadFt => UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm);

    // По finish-хордам до шагов плана. Id стыка получают обе выжившие линии; снятая хорда соседу свой Id не отдаёт.
    public static List<DimLine> Attach(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<DimLine> joinSources,
        PlanHostSnapshot hosts)
    {
        var probe = new RoomBoundaryElementProbe.Probe(hosts);
        var probed = new Dictionary<(long X, long Y), ElementId>();
        Source[] sources = Sources(lines, joinSources, hosts.CutElevation);
        DimensionLineIds.NeighborEndIndex neighbors = new([.. sources.Select(static source => source.Segment)]);
        var cornerIds = new HashSet<ElementId>[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            cornerIds[index] = [];
        }

        for (int sourceIndex = 0; sourceIndex < sources.Length; sourceIndex++)
        {
            Source own = sources[sourceIndex];
            if (own.Line < 0)
            {
                continue;
            }

            AdoptCorner(own, own.Segment.Start);
            AdoptCorner(own, own.Segment.End);
        }

        Dictionary<long, XYZ>? wallDirections = lines.Any(static line => line.PerpendicularOnly) ? WallDirections(hosts) : null;
        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            DimLine line = lines[index];
            if (cornerIds[index].Count > 0)
            {
                line = line.WithAdopted(cornerIds[index], "corner");
            }

            if (line.PerpendicularOnly && wallDirections is not null)
            {
                line = line.WithoutParallel(raw => wallDirections.TryGetValue(raw, out XYZ? direction) ? direction : null);
            }

            var ids = new SortedSet<long>(hosts.CollectOutlineIds(line.Span, PadFt));
            ids.UnionWith(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;

        void AdoptCorner(Source own, XYZ point)
        {
            neighbors.CollectNear(point, hit =>
            {
                Source neighbor = sources[hit];
                if (!DimensionLineIds.IsCornerAt(own.Segment, neighbor.Segment, point))
                {
                    return;
                }

                ElementId id = ProbeAt(point, own.Segment);
                if (id == ElementId.InvalidElementId)
                {
                    return;
                }

                cornerIds[own.Line].Add(id);
                if (neighbor.Line >= 0)
                {
                    cornerIds[neighbor.Line].Add(id);
                }
            });
        }

        // Ключ — целые мм. Второй Resolve той же точки читает тот же Id.
        ElementId ProbeAt(XYZ point, DimensionLineIds.BoundSegment segment)
        {
            var key = ((long)Math.Round(UnitManager.FootToMm(point.X)), (long)Math.Round(UnitManager.FootToMm(point.Y)));
            if (probed.TryGetValue(key, out ElementId? cached) && cached is not null)
            {
                return cached;
            }

            ElementId id = probe.Resolve(point, [segment.Start, segment.End]);
            probed[key] = id;
            return id;
        }
    }

    // Ось прямых стен вида по Id. Дуга и колонна сюда не входят: их Id остаётся.
    private static Dictionary<long, XYZ> WallDirections(PlanHostSnapshot hosts)
    {
        var directions = new Dictionary<long, XYZ>();
        foreach (PlanHostSnapshot.Host host in hosts.Hosts)
        {
            if (host.IsWall && host.LocationCurve is Line axis)
            {
                _ = directions.TryAdd(ElementIdHelper.GetRaw(host.Id), axis.Direction);
            }
        }

        return directions;
    }

    // Уникальные BoundaryElementId линии (свои, Id угла и Id, забранные Shared), без Outline.
    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
        => [.. new SortedSet<long>(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw))];

    private readonly record struct Source(DimensionLineIds.BoundSegment Segment, int Line);

    // Хорда — объект Revit: склейка переносит ту же ссылку, по ней и владелец.
    private static Source[] Sources(IReadOnlyList<DimLine> lines, IReadOnlyList<DimLine> joinSources, double cutZ)
    {
        var owner = new Dictionary<Line, int>(ChordIdentity.Instance);
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            foreach (Line chord in lines[lineIndex].Chords)
            {
                owner[chord] = lineIndex;
            }
        }

        return [.. joinSources
            .SelectMany(static source => source.Chords)
            .Select(chord => new Source(
                new(AtCut(chord.GetEndPoint(0), cutZ), AtCut(chord.GetEndPoint(1), cutZ)),
                owner.TryGetValue(chord, out int lineIndex) ? lineIndex : -1))];
    }

    private static XYZ AtCut(XYZ point, double cutZ) => new(point.X, point.Y, cutZ);

    private sealed class ChordIdentity : IEqualityComparer<Line>
    {
        internal static readonly ChordIdentity Instance = new();

        public bool Equals(Line? left, Line? right) => ReferenceEquals(left, right);

        public int GetHashCode(Line chord) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(chord);
    }
}
