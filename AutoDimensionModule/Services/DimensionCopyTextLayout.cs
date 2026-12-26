using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Подготовка переноса текста; читатели Revit вызываются только после проверки состава сегментов.</summary>
internal static class DimensionCopyTextLayout
{
    internal sealed record Snapshot(CopyLinePlan Line, IReadOnlyList<double> Alongs, bool Whole);

    internal sealed record SourceText(XYZ? Position, XYZ? LeaderPosition)
    {
        internal string Prefix { get; init; } = string.Empty;
        internal string Suffix { get; init; } = string.Empty;
        internal string Above { get; init; } = string.Empty;
        internal string Below { get; init; } = string.Empty;
        internal string ValueOverride { get; init; } = string.Empty;
    }

    internal sealed record Placement(int TargetIndex, XYZ Mid, bool KeepDefaultPosition);

    internal sealed record TargetPlan(bool CanApply, Placement?[] Placements, bool? HasLeader, string Detail);

    internal static CopyTextLayout? CaptureSource(Snapshot source, Func<IReadOnlyList<double>> readOrigins, Func<int, SourceText> readText, Func<bool?> readHasLeader, DimensionCopyTolerances tolerances)
    {
        double[] alongs = [.. source.Alongs.OrderBy(static along => along)];
        if (source.Whole && alongs.Length < 2)
        {
            return null;
        }

        IReadOnlyList<double> origins = source.Whole ? [] : readOrigins();
        int[] intervals = source.Whole ? [0] : DimensionCopyGeometry.TextIntervals(alongs, origins);
        if (!source.Whole && intervals.Length != origins.Count)
        {
            return null;
        }

        var segments = new CopySegmentText[intervals.Length];
        for (int index = 0; index < intervals.Length; index++)
        {
            int interval = intervals[index];
            XYZ mid = DimensionCopyGeometry.SegmentMid(source.Line, alongs, interval, source.Whole);
            SourceText text = readText(index);
            segments[index] = new CopySegmentText(
                interval,
                OffsetFrom(text.Position, mid, source.Line.Direction, tolerances.TextFt),
                OffsetFrom(text.LeaderPosition, mid, source.Line.Direction, tolerances.TextFt),
                text.Prefix, text.Suffix, text.Above, text.Below, text.ValueOverride);
        }

        return new CopyTextLayout(segments, source.Whole ? readHasLeader() : null);
    }

    internal static TargetPlan PlanTarget(Snapshot target, CopyTextLayout source, Func<IReadOnlyList<double>> readOrigins, DimensionCopyTolerances tolerances)
    {
        double[] alongs = [.. target.Alongs.OrderBy(static along => along)];
        string detail = "target alongs mm " + string.Join(",", alongs.Select(static along =>
            UnitManager.FootToMm(along).ToString("0.###", CultureInfo.InvariantCulture)));
        if (source.Segments.Select(static segment => segment.Interval).Distinct().Count() != source.Segments.Count)
        {
            return new TargetPlan(false, [], null, "source segment intervals are not unique; text skipped");
        }

        int intervalCount = target.Whole ? 1 : alongs.Length - 1;
        var targets = new Dictionary<int, int>();
        if (alongs.Length >= 2 && source.Segments.Count == intervalCount)
        {
            if (target.Whole)
            {
                targets.Add(0, 0);
            }
            else
            {
                IReadOnlyList<double> origins = readOrigins();
                int[] intervals = DimensionCopyGeometry.TextIntervals(alongs, origins);
                if (intervals.Length != origins.Count)
                {
                    return new TargetPlan(false, [], null, "target segment origins are missing or ambiguous; text skipped");
                }

                for (int index = 0; index < intervals.Length; index++)
                {
                    targets.Add(intervals[index], index);
                }
            }
        }

        if (targets.Count != source.Segments.Count)
        {
            return new TargetPlan(false, [], null, detail + "; segments " + targets.Count + " != " + source.Segments.Count);
        }

        var placements = new Placement?[source.Segments.Count];
        for (int index = 0; index < placements.Length; index++)
        {
            CopySegmentText text = source.Segments[index];
            if (targets.TryGetValue(text.Interval, out int targetIndex))
            {
                XYZ mid = DimensionCopyGeometry.SegmentMid(target.Line, alongs, text.Interval, target.Whole);
                bool keepDefault = DimensionCopyGeometry.KeepDefaultTextPosition(text.TextOffset, target.Line.Direction, tolerances.PositionFt);
                placements[index] = new Placement(targetIndex, mid, keepDefault);
            }
        }

        bool? hasLeader = target.Whole && source.Segments.Count > 0
            && !DimensionCopyGeometry.KeepDefaultTextPosition(source.Segments[0].TextOffset, target.Line.Direction, tolerances.PositionFt)
            ? source.HasLeader : null;
        return new TargetPlan(true, placements, hasLeader, detail);
    }

    private static XYZ? OffsetFrom(XYZ? point, XYZ mid, XYZ direction, double tolerance)
    {
        if (point is null)
        {
            return null;
        }

        XYZ offset = PlanarMath.Flatten(point - mid);
        double along = offset.DotProduct(direction);
        return Math.Abs(along) <= tolerance ? offset - (direction * along) : offset;
    }
}
