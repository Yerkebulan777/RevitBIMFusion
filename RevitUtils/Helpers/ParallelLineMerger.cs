using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

[Obsolete("Use GeometryUtils.ParallelLineMerger")]
public static class ParallelLineMerger
{
    private sealed record GeoLine<T>(
        GeometryUtils.TopologyPoint Direction,
        GeometryUtils.TopologyPoint Perpendicular,
        double AlongMin,
        double AlongMax,
        double PerpOffset,
        IReadOnlyList<T> Payloads) : GeometryUtils.IParallelLineSegment<T>
    {
        public static GeoLine<T> Create(
            GeometryUtils.TopologyPoint direction,
            GeometryUtils.TopologyPoint perpendicular,
            double alongMin,
            double alongMax,
            double perpOffset,
            IReadOnlyList<T> payloads) =>
            new(direction, perpendicular, alongMin, alongMax, perpOffset, payloads);
    }

    // WHY: obsolete shim Line/XYZ → GeometryUtils.ParallelLineMerger.CreateSegment
    [Obsolete("Use GeometryUtils.ParallelLineMerger.CreateSegment")]
    public static MergedLine<T> CreateSegment<T>(Line segment, XYZ perpendicularHint, T payload)
    {
        if (segment is null)
        {
            throw new ArgumentNullException(nameof(segment));
        }

        if (perpendicularHint is null)
        {
            throw new ArgumentNullException(nameof(perpendicularHint));
        }

        if (payload is null)
        {
            throw new ArgumentNullException(nameof(payload));
        }

        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            throw new ArgumentException("Segment length is zero.", nameof(segment));
        }

        GeoLine<T> geo = GeometryUtils.ParallelLineMerger.CreateSegment<GeoLine<T>, T>(
            ToTopologyPoint(start),
            ToTopologyPoint(end),
            ToTopologyPoint(perpendicularHint),
            payload,
            GeoLine<T>.Create);

        return FromGeometry(geo);
    }

    // WHY: obsolete shim Merge (мм, overlap=parallel) → GeometryUtils
    [Obsolete("Use GeometryUtils.ParallelLineMerger.Merge")]
    public static List<MergedLine<T>> Merge<T>(
        IReadOnlyList<MergedLine<T>> segments,
        double parallelOffsetThresholdMm,
        double collinearGapThresholdMm) =>
        MergeCore(segments, parallelOffsetThresholdMm, parallelOffsetThresholdMm, collinearGapThresholdMm);

    // WHY: obsolete shim Merge (мм, отдельный overlap) → GeometryUtils
    [Obsolete("Use GeometryUtils.ParallelLineMerger.Merge")]
    public static List<MergedLine<T>> Merge<T>(
        IReadOnlyList<MergedLine<T>> segments,
        double parallelOffsetThresholdMm,
        double overlapParallelOffsetThresholdMm,
        double collinearGapThresholdMm) =>
        MergeCore(segments, parallelOffsetThresholdMm, overlapParallelOffsetThresholdMm, collinearGapThresholdMm);

    private static List<MergedLine<T>> MergeCore<T>(
        IReadOnlyList<MergedLine<T>> segments,
        double parallelOffsetThresholdMm,
        double overlapParallelOffsetThresholdMm,
        double collinearGapThresholdMm)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return [];
        }

        if (parallelOffsetThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parallelOffsetThresholdMm));
        }

        if (overlapParallelOffsetThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(overlapParallelOffsetThresholdMm));
        }

        if (collinearGapThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(collinearGapThresholdMm));
        }

        var geoSegments = new GeoLine<T>[segments.Count];

        for (int idx = 0; idx < segments.Count; idx++)
        {
            geoSegments[idx] = ToGeometry(segments[idx]);
        }

        List<GeoLine<T>> merged = GeometryUtils.ParallelLineMerger.Merge<GeoLine<T>, T>(
            geoSegments,
            UnitManager.MmToFoot(parallelOffsetThresholdMm),
            UnitManager.MmToFoot(overlapParallelOffsetThresholdMm),
            UnitManager.MmToFoot(collinearGapThresholdMm),
            GeoLine<T>.Create);

        var result = new List<MergedLine<T>>(merged.Count);

        foreach (GeoLine<T> item in merged)
        {
            result.Add(FromGeometry(item));
        }

        return result;
    }

    private static GeometryUtils.TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    private static XYZ ToXyz(GeometryUtils.TopologyPoint point) => new(point.X, point.Y, 0);

    private static GeoLine<T> ToGeometry<T>(MergedLine<T> segment) =>
        GeoLine<T>.Create(
            ToTopologyPoint(segment.Direction),
            ToTopologyPoint(segment.Perpendicular),
            segment.AlongMin,
            segment.AlongMax,
            segment.PerpOffset,
            segment.Payloads);

    private static MergedLine<T> FromGeometry<T>(GeoLine<T> segment) =>
        new(
            ToXyz(segment.Direction),
            ToXyz(segment.Perpendicular),
            segment.AlongMin,
            segment.AlongMax,
            segment.PerpOffset,
            segment.Payloads);
}
