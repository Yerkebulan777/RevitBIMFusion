using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Revit-обёртка привязки Id: BoundId ∪ пробник угла ∪ Outline-полоса через outline-port snapshot.
internal static class RoomLineDimensionIdCollector
{
    private static double PadFt => UnitManager.MmToFoot(DimensionThresholds.DimensionIdOutlineMm);

    // Угол ищется по сегментам отделки до шагов плана (joinSources). В точке стыка — тот же
    // квадрат 150×150, что у BoundaryElementId грани. Найденный Id получают обе выжившие линии;
    // снятый сегмент свой BoundaryElementId соседу не отдаёт.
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

        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            DimLine line = lines[index];
            if (cornerIds[index].Count > 0)
            {
                line = line.WithAdoptedBoundaryElementIds(cornerIds[index], "corner");
            }

            var ids = new SortedSet<long>(DimensionLineIds.CollectRoom(
                line.Span,
                BoundSegments(line, hosts.CutElevation),
                PadFt,
                hosts.CollectOutlineIds));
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

        // Две стороны одного угла ближе 1 мм. Второй Resolve читает тот же Id.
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

    // Уникальные BoundaryElementId линии (сегменты, Id угла и Id, забранные Shared), без Outline.
    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
        => [.. new SortedSet<long>(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw))];

    private readonly record struct Source(DimensionLineIds.BoundSegment Segment, int Line);

    private static Source[] Sources(IReadOnlyList<DimLine> lines, IReadOnlyList<DimLine> joinSources, double cutZ)
    {
        var owner = new Dictionary<RoomBoundarySegment, int>(SegmentIdentity.Instance);
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            foreach (RoomBoundarySegment segment in lines[lineIndex].Segments)
            {
                owner[segment] = lineIndex;
            }
        }

        var sources = new List<Source>();
        foreach (DimLine source in joinSources)
        {
            foreach (RoomBoundarySegment segment in source.Segments)
            {
                int line = owner.TryGetValue(segment, out int lineIndex) ? lineIndex : -1;
                sources.Add(new Source(Bound(segment, cutZ), line));
            }
        }

        return [.. sources];
    }

    private static List<DimensionLineIds.BoundSegment> BoundSegments(DimLine line, double cutZ)
        => [.. line.Segments.Select(segment => Bound(segment, cutZ))];

    private static DimensionLineIds.BoundSegment Bound(RoomBoundarySegment segment, double cutZ)
        => new(
            AtCut(segment.Segment.GetEndPoint(0), cutZ),
            AtCut(segment.Segment.GetEndPoint(1), cutZ),
            segment.BoundaryElementId == ElementId.InvalidElementId ? 0 : ElementIdHelper.GetRaw(segment.BoundaryElementId));

    private static XYZ AtCut(XYZ point, double cutZ) => new(point.X, point.Y, cutZ);

    private sealed class SegmentIdentity : IEqualityComparer<RoomBoundarySegment>
    {
        internal static readonly SegmentIdentity Instance = new();

        public bool Equals(RoomBoundarySegment? left, RoomBoundarySegment? right) => ReferenceEquals(left, right);

        public int GetHashCode(RoomBoundarySegment segment) => RuntimeHelpers.GetHashCode(segment);
    }
}
