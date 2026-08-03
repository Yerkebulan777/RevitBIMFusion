using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourBuilder
{
    private const double GeometryTolerance = 1e-9;
    private static readonly double _naturalGap = UnitManager.MmToFoot(DimensionThresholds.ContourVertexMergeMm);
    private static readonly double _maxExtension = UnitManager.MmToFoot(DimensionThresholds.ContourRayMaxExtensionMm);

    internal sealed record BuildResult(List<Line> Lines, int WallCount, int SourceSegmentCount, WallContourStats Stats);

    internal static BuildResult Build(PerimeterFindResult perimeter, View view, ILogger? logger = null)
    {
        IReadOnlyList<WallContourSourceSegment> sources = perimeter.WallContourSegments;
        int wallCount = sources.Select(segment => segment.SourceId).Distinct().Count();
        WallContourBuildResult contour = WallContourRayCloser.Close(sources, _maxExtension, _naturalGap, GeometryTolerance);

        if (contour.FailureReason is not null)
        {
            LogHangInfo(contour.Hangs, logger);
            logger?.LogWarning(
                "Контур периметра: стеновой контур не построен — {Reason}",
                contour.FailureReason);
            return EmptyResult(wallCount, sources.Count, contour.Stats);
        }

        if (contour.Edges.Count < 3)
        {
            logger?.LogWarning("Контур периметра: меньше трёх итоговых сторон");
            return EmptyResult(wallCount, sources.Count, contour.Stats);
        }

        double elevation = view.Origin.Z;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        var lines = new List<Line>(contour.Edges.Count);

        for (int index = 0; index < contour.Edges.Count; index++)
        {
            WallContourEdge edge = contour.Edges[index];
            TopologyPoint delta = edge.End - edge.Start;

            if (edge.Kind == WallContourEdgeKind.Wall
                && Math.Abs(edge.WallDirection.Cross(delta)) > GeometryTolerance * Math.Max(1, delta.Length))
            {
                logger?.LogWarning(
                    "Контур периметра: сторона {Index} стены {ElementId} не параллельна сохранённому направлению",
                    index,
                    edge.SourceId);
                return EmptyResult(wallCount, sources.Count, contour.Stats);
            }

            var start = new XYZ(edge.Start.X, edge.Start.Y, elevation);
            var end = new XYZ(edge.End.X, edge.End.Y, elevation);

            if (!XYZ.IsWithinLengthLimits(start) || !XYZ.IsWithinLengthLimits(end))
            {
                logger?.LogWarning(
                    "Контур периметра: координаты стороны {Index} вне допустимых пределов Revit",
                    index);
                return EmptyResult(wallCount, sources.Count, contour.Stats);
            }

            if (start.DistanceTo(end) < shortCurveTolerance)
            {
                logger?.LogWarning(
                    "Контур периметра: сторона {Index} короче ShortCurveTolerance",
                    index);
                return EmptyResult(wallCount, sources.Count, contour.Stats);
            }

            lines.Add(Line.CreateBound(start, end));
        }

        return new BuildResult(lines, wallCount, sources.Count, contour.Stats);
    }

    private static BuildResult EmptyResult(int wallCount, int sourceSegmentCount, WallContourStats stats) =>
        new([], wallCount, sourceSegmentCount, stats);

    private static void LogHangInfo(IReadOnlyList<WallContourHangInfo> hangs, ILogger? logger)
    {
        if (logger is null || hangs.Count == 0)
        {
            return;
        }

        foreach (WallContourHangInfo info in hangs)
        {
            logger.LogWarning(
                "Контур периметра: висящий {End} стены {ElementId} ({X:F0},{Y:F0}) мм, ближайшая непараллельная на {Distance:F0} мм",
                info.IsStartEnd ? "start" : "end",
                info.SourceId,
                UnitManager.FootToMm(info.EndPoint.X),
                UnitManager.FootToMm(info.EndPoint.Y),
                double.IsPositiveInfinity(info.NearestNonParallelDistance)
                    ? double.NaN
                    : UnitManager.FootToMm(info.NearestNonParallelDistance));
        }
    }
}
