using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

[Obsolete("Use GeometryUtils.ParallelLineMerger")]
public static class ParallelLineMerger
{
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

        GeometryUtils.CanonicalLine<T> geo = GeometryUtils.ParallelLineMerger.CreateSegment(
            ToTopologyPoint(start),
            ToTopologyPoint(end),
            ToTopologyPoint(perpendicularHint),
            payload);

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

        var geoSegments = new GeometryUtils.CanonicalLine<T>[segments.Count];

        for (int idx = 0; idx < segments.Count; idx++)
        {
            geoSegments[idx] = ToGeometry(segments[idx]);
        }

        List<GeometryUtils.CanonicalLine<T>> merged = GeometryUtils.ParallelLineMerger.Merge(
            geoSegments,
            UnitManager.MmToFoot(parallelOffsetThresholdMm),
            UnitManager.MmToFoot(overlapParallelOffsetThresholdMm),
            UnitManager.MmToFoot(collinearGapThresholdMm));

        var result = new List<MergedLine<T>>(merged.Count);

        foreach (GeometryUtils.CanonicalLine<T> item in merged)
        {
            result.Add(FromGeometry(item));
        }

        return result;
    }

    private static GeometryUtils.TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    private static XYZ ToXyz(GeometryUtils.TopologyPoint point) => new(point.X, point.Y, 0);

    private static GeometryUtils.CanonicalLine<T> ToGeometry<T>(MergedLine<T> segment) =>
        new(
            ToTopologyPoint(segment.Direction),
            ToTopologyPoint(segment.Perpendicular),
            segment.AlongMin,
            segment.AlongMax,
            segment.PerpOffset,
            segment.Payloads);

    private static MergedLine<T> FromGeometry<T>(GeometryUtils.CanonicalLine<T> segment) =>
        new(
            ToXyz(segment.Direction),
            ToXyz(segment.Perpendicular),
            segment.AlongMin,
            segment.AlongMax,
            segment.PerpOffset,
            segment.Payloads);
}
