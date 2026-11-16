using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContour
{
    private const double GeometryTolerance = 1e-9;

    private static double MinTurnSin => DimensionThresholds.ContourMinTurnSin;
    private static double CollinearGap => UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static double CollinearPerp => UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
    private static double MaxExtension => UnitManager.MmToFoot(DimensionThresholds.ReachToWallMaxMm);
    private static double FacadeExtendMax => UnitManager.MmToFoot(DimensionThresholds.ContourFacadeExtendMaxMm);
    private static double MaxParallelStubSin => Math.Sin(DimensionThresholds.ContourParallelStubMaxDeg * Math.PI / 180.0);
    private static double ParallelMaxSin => Math.Sin(VectorHelper.ParallelAngle);
    private static double GuideMinWidth => UnitManager.MmToFoot(DimensionThresholds.PerimeterContourGuideMinWidthMm);
    private static double GuideMinLength => UnitManager.MmToFoot(DimensionThresholds.PerimeterContourGuideMinLengthMm);
    private static double SlabCover => UnitManager.MmToFoot(DimensionThresholds.PerimeterSlabCoverMm);
    private static double MinFacadeLength => UnitManager.MmToFoot(DimensionThresholds.PerimeterMinFacadeLengthMm);

    internal static List<DimLine> BuildDimensionLines(
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> rawColumnAxisSegments,
        View view,
        PlanHostSnapshot hosts,
        GridFloodFill? floodGrid,
        TraceIds traceIds)
    {
        IReadOnlyList<WallContourSourceSegment> boxedWallSegments = WallContourCurveBoxer.BoxCurvedRuns(
            rawWallSegments,
            CollinearPerp,
            MinTurnSin,
            GeometryTolerance);
        IReadOnlyList<WallContourSourceSegment> guidedWallSegments = WallContourThickGuide.AlignThinToThick(
            boxedWallSegments,
            GuideMinWidth,
            CollinearPerp,
            ParallelMaxSin,
            CollinearGap);

        IReadOnlyList<WallContourSourceSegment> sources = MergeContourSegments(guidedWallSegments, rawColumnAxisSegments);

        WallContourBuildResult contour = WallContourRayCloser.Close(
            sources,
            MaxExtension,
            CollinearPerp,
            GeometryTolerance,
            MinTurnSin,
            MaxParallelStubSin,
            CollinearPerp);

        LogContourBuild(guidedWallSegments, sources, contour);
        bool closerOpen = contour.FailureReason is not null;
        HashSet<long> droppedIds = [.. contour.Dropped.Select(static info => info.SourceId)];

        List<WallContourSourceSegment> facadeStitchSources = PerimeterContourStitch.FacadeSources(sources, rawColumnAxisSegments, contour);
        WallContourBuildResult? facadeStitched = TryStitchFallback(contour, facadeStitchSources, FacadeExtendMax);
        if (facadeStitched is not null && !PerimeterContourStitch.KeepsCloserWalls(contour, facadeStitched, facadeStitchSources))
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Contour, "facade stitch rejected: skips a closer wall");
            facadeStitched = null;
        }

        contour = facadeStitched ?? contour;

        List<WallContourSourceSegment> keptStitchSources = [.. sources.Where(source => !droppedIds.Contains(source.SourceId))];
        contour = TryStitchFallback(contour, keptStitchSources, MaxExtension) ?? contour;
        if (contour.FailureReason is not null && view is ViewPlan plan)
        {
            contour = TryStitchSlabGaps(contour, keptStitchSources, plan, hosts.CutElevation) ?? contour;
        }

        if (closerOpen && contour.FailureReason is null)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Contour, "closed by stitch fallback");
        }

        IReadOnlyList<PerimeterEdgeOuterFace.OuterEdge> outerEdges = PerimeterEdgeOuterFace.AlignToOuterFaces(
            contour.Edges,
            guidedWallSegments,
            floodGrid,
            CollinearPerp,
            MinTurnSin,
            GuideMinWidth,
            GuideMinLength);

        double elevation = hosts.CutElevation;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        return ToRevitDimLines(outerEdges, view, hosts, elevation, shortCurveTolerance, traceIds);
    }

    private static void LogContourBuild(
        IReadOnlyList<WallContourSourceSegment> walls,
        IReadOnlyList<WallContourSourceSegment> sources,
        WallContourBuildResult contour)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.Contour))
        {
            return;
        }

        HashSet<long> sourceIds = [.. sources.Select(static source => source.SourceId)];
        Log("merged into sources " + Ids(walls.Select(static wall => wall.SourceId).Where(id => !sourceIds.Contains(id))));
        if (sources.Count > 0)
        {
            Log("sources " + string.Join("; ", sources.Select(static source => source.SourceId
                + " " + FormatPoint(source.Start) + ".." + FormatPoint(source.End)
                + " w=" + DimLineLogText.FormatFeetAsWholeMm(source.Width))));
        }

        foreach (WallContourHangInfo hang in contour.Hangs)
        {
            Log("hang " + hang.SourceId + (hang.IsStartEnd ? " start " : " end ") + FormatPoint(hang.EndPoint)
                + " nearest non-parallel " + DimLineLogText.FormatFeetAsWholeMm(hang.NearestNonParallelDistance) + " mm");
        }

        if (contour.FailureReason is not null)
        {
            Log("open: " + contour.FailureReason + "; edges " + contour.Edges.Count + ", hangs " + contour.Hangs.Count);
        }

        if (contour.Dropped.Count > 0)
        {
            Log("dropped " + Ids(contour.Dropped.Select(static info => info.SourceId)));
        }

        static string Ids(IEnumerable<long> ids) => string.Join(",", ids.Distinct().OrderBy(static id => id));

        static void Log(string line) => DimLineJournal.LogStageMessage(DimLineStyles.Contour, line);
    }

    private static string FormatPoint(XYZ point)
        => "(" + DimLineLogText.FormatFeetAsWholeMm(point.X) + "," + DimLineLogText.FormatFeetAsWholeMm(point.Y) + ")";

    // Last resort: the uncovered slab outline stands in for missing walls and becomes gap connectors.
    private static WallContourBuildResult? TryStitchSlabGaps(
        WallContourBuildResult closer,
        IReadOnlyList<WallContourSourceSegment> walls,
        ViewPlan view,
        double cutZ)
    {
        foreach (PerimeterSlabOutline.Slab slab in PerimeterSlabOutline.Collect(view, cutZ))
        {
            List<WallContourSourceSegment> gaps = SlabEdgeGaps.Uncovered(slab.Edges, slab.Id, walls, SlabCover, MinFacadeLength, ParallelMaxSin);
            if (gaps.Count == 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Contour, "slab " + slab.Id + ": no open edge");
                continue;
            }

            List<WallContourSourceSegment> stitchSources = [.. walls, .. gaps];
            WallContourBuildResult? stitched = TryStitchFallback(closer, stitchSources, MaxExtension);
            if (stitched is null || !PerimeterContourStitch.KeepsCloserWalls(closer, stitched, stitchSources))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Contour, "slab " + slab.Id + ": " + gaps.Count + " open edges did not close the contour");
                continue;
            }

            DimLineJournal.LogStageMessage(DimLineStyles.Contour, "closed by slab " + slab.Id + " with " + gaps.Count + " open edges");
            return stitched with
            {
                Edges = [.. stitched.Edges.Select(edge => edge.SourceId == slab.Id
                    ? edge with { Kind = WallContourEdgeKind.GapConnector, SourceId = 0 }
                    : edge)],
            };
        }

        return null;
    }

    private static WallContourBuildResult? TryStitchFallback(
        WallContourBuildResult contour,
        IReadOnlyList<WallContourSourceSegment> stitchSources,
        double maxExtension)
    {
        if (contour.FailureReason is null)
        {
            return null;
        }

        var preferredStartIds = new HashSet<long>(
            contour.Edges
                .Where(edge => edge.Kind == WallContourEdgeKind.Wall)
                .Select(edge => edge.SourceId));
        if (preferredStartIds.Count == 0)
        {
            preferredStartIds = [.. stitchSources.Select(source => source.SourceId)];
        }

        WallContourBuildResult? stitched = WallContourTipStitcher.TryStitch(
            stitchSources,
            maxExtension,
            GeometryTolerance,
            preferredStartIds,
            MinTurnSin);

        return stitched is null ? null : (stitched with { Dropped = contour.Dropped });
    }

    private static IReadOnlyList<WallContourSourceSegment> MergeContourSegments(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments)
    {
        if (wallSegments.Count == 0 && columnAxisSegments.Count == 0)
        {
            return [];
        }

        return WallContourSegmentMerger.MergeCollinearOverlapping(
            [.. wallSegments, .. columnAxisSegments],
            CollinearPerp,
            CollinearGap,
            GuideMinWidth);
    }

    private static List<DimLine> ToRevitDimLines(
        IReadOnlyList<PerimeterEdgeOuterFace.OuterEdge> edges,
        View view,
        PlanHostSnapshot hosts,
        double elevation,
        double shortCurveTolerance,
        TraceIds traceIds)
    {
        var lines = new List<DimLine>(edges.Count);
        var probe = new RoomBoundaryElementProbe.Probe(hosts, DimensionThresholds.PerimeterSquareMm);
        var pending = new List<(int Index, string Kind, IReadOnlyList<long> Ids)>();

        foreach ((WallContourEdge edge, XYZ outward, IReadOnlyList<long> layerIds, IReadOnlyList<long> behind) in edges)
        {
            if (!IsParallelToWall(edge))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Contour, "skip not-parallel " + edge.SourceId);
                continue;
            }

            if (!TryCreateLine(edge.Start, edge.End, elevation, shortCurveTolerance, out Line? line))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Contour, "skip short " + edge.SourceId);
                continue;
            }

            RoomLineCornerJoin.AxisSpan span = SpanOf(edge, outward);
            (DimLine dimLine, long[] probeSkip) = ToDimLine(line!, span, edge, layerIds, behind, view, probe, traceIds);
            lines.Add(dimLine);
            if (behind.Count > 0)
            {
                pending.Add((lines.Count - 1, "behind", behind));
            }

            if (probeSkip.Length > 0)
            {
                pending.Add((lines.Count - 1, "probe-skip", probeSkip));
            }
        }

        AdoptCornerIds(lines, probe, view, elevation);
        foreach ((int index, string kind, IReadOnlyList<long> ids) in pending)
        {
            DimLine noted = lines[index];
            long[] left = [.. ids.Where(id => !noted.Adopted.ContainsKey(id))];
            if (left.Length > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Contour, "#" + noted.TraceId + " " + kind + " " + string.Join(",", left));
            }
        }

        return lines;
    }

    private static void AdoptCornerIds(List<DimLine> lines, RoomBoundaryElementProbe.Probe probe, View view, double elevation)
    {
        var segments = new DimensionLineIds.BoundSegment[lines.Count];
        var cornerIds = new HashSet<ElementId>[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            RoomLineCornerJoin.AxisSpan span = lines[index].Span;
            segments[index] = new(
                RoomLineCornerJoin.GetPointAt(span, span.AlongMin, elevation),
                RoomLineCornerJoin.GetPointAt(span, span.AlongMax, elevation));
            cornerIds[index] = [];
        }

        DimensionLineIds.NeighborEndIndex neighbors = new(segments);
        for (int index = 0; index < lines.Count; index++)
        {
            AdoptNearbyCornerIds(index, segments[index].Start);
            AdoptNearbyCornerIds(index, segments[index].End);
        }

        for (int index = 0; index < lines.Count; index++)
        {
            if (cornerIds[index].Count == 0)
            {
                continue;
            }

            DimLine adopted = lines[index].WithAdopted(cornerIds[index], "corner");
            if (ReferenceEquals(adopted, lines[index]))
            {
                continue;
            }

            var ids = new SortedSet<long>(adopted.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            lines[index] = (adopted with { DimensionElementIds = [.. ids] }).WithBoundaryWeight(view);
        }

        void AdoptNearbyCornerIds(int index, XYZ point)
        {
            neighbors.CollectNear(point, hit =>
            {
                if (!DimensionLineIds.IsCornerAt(segments[index], segments[hit], point))
                {
                    return;
                }

                DimensionLineIds.BoundSegment segment = segments[index];
                foreach (ElementId id in probe.FindIntersectingElements(point, [segment.Start, segment.End]))
                {
                    cornerIds[index].Add(id);
                    cornerIds[hit].Add(id);
                }
            });
        }
    }

    private static bool IsParallelToWall(WallContourEdge edge)
    {
        if (edge.Kind != WallContourEdgeKind.Wall)
        {
            return true;
        }

        XYZ delta = edge.End - edge.Start;
        double length = delta.GetLength();
        double maxDeviation = ParallelMaxSin * length;
        double crossAbs = Math.Abs(PlanarMath.CrossZ(edge.WallDirection, delta));
        return length > GeometryTolerance && crossAbs <= maxDeviation;
    }

    private static (DimLine Line, long[] ProbeSkip) ToDimLine(
        Line line,
        RoomLineCornerJoin.AxisSpan span,
        WallContourEdge edge,
        IReadOnlyList<long> layerIds,
        IReadOnlyList<long> behind,
        View view,
        RoomBoundaryElementProbe.Probe probe,
        TraceIds traceIds)
    {
        long source = edge.Kind == WallContourEdgeKind.GapConnector ? 0 : edge.SourceId;
        var adopted = new Dictionary<long, string>();
        if (source != 0)
        {
            AddAdoptedId(source, "contour");
            foreach (long layer in layerIds)
            {
                AddAdoptedId(layer, "contour");
            }
        }

        List<(XYZ Start, XYZ End, ElementId Id)> pieces = probe.SplitIntoProbedPieces(line.GetEndPoint(0), line.GetEndPoint(1));
        foreach ((XYZ _, XYZ _, ElementId id) in pieces)
        {
            if (id != ElementId.InvalidElementId)
            {
                AddAdoptedId(ElementIdHelper.GetRaw(id), "probe");
            }
        }

        var seen = new HashSet<long>(behind);
        var skip = new SortedSet<long>();
        foreach ((XYZ start, XYZ end, _) in pieces)
        {
            foreach (ElementId id in probe.FindIntersectingElements((start + end) * 0.5, [start, end]))
            {
                long raw = ElementIdHelper.GetRaw(id);
                if (raw != 0 && !adopted.ContainsKey(raw) && seen.Add(raw))
                {
                    _ = skip.Add(raw);
                }
            }
        }

        return (new DimLine(
            span.Direction,
            span.ShiftNormal,
            span.AlongMin,
            span.AlongMax,
            span.PerpOffset,
            [])
        {
            Weight = BoundaryWeight.Auxiliary,
            HostId = source,
            Adopted = adopted,
            DimensionElementIds = [.. adopted.Keys.OrderBy(static raw => raw)],
            TraceId = traceIds.Allocate(),
        }.WithBoundaryWeight(view), [.. skip]);

        void AddAdoptedId(long raw, string reason)
        {
            if (raw != 0 && !adopted.ContainsKey(raw))
            {
                adopted.Add(raw, reason);
            }
        }
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(WallContourEdge edge, XYZ outward)
    {
        XYZ start = edge.Start;
        XYZ end = edge.End;
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, 0, 0);
        }

        // Склеенное ребро допускает небольшой наклон (ParallelAngle), а Revit требует направление размера, совпадающее с нормалями граней.
        XYZ direction = edge.Kind == WallContourEdgeKind.Wall && !edge.WallDirection.IsZeroLength()
            ? new XYZ(edge.WallDirection.X, edge.WallDirection.Y, 0).Normalize() * Math.Sign(edge.WallDirection.DotProduct(delta))
            : delta.Normalize();
        return RoomLineCornerJoin.CreateAxisSpan(start, end, direction, VectorHelper.ShiftToward(direction, outward));
    }

    private static bool TryCreateLine(
        XYZ startPoint,
        XYZ endPoint,
        double elevation,
        double shortCurveTolerance,
        out Line? line)
    {
        line = null;
        XYZ start = new(startPoint.X, startPoint.Y, elevation);
        XYZ end = new(endPoint.X, endPoint.Y, elevation);

        if (!XYZ.IsWithinLengthLimits(start) || !XYZ.IsWithinLengthLimits(end))
        {
            return false;
        }

        if (start.DistanceTo(end) < shortCurveTolerance)
        {
            return false;
        }

        line = Line.CreateBound(start, end);
        return true;
    }
}
