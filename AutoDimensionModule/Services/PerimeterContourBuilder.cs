using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Адаптер GeometryUtils → Revit: валидные стороны контура и оси висящих участков.
/// </summary>
internal static class PerimeterContourBuilder
{
    private const double GeometryTolerance = 1e-9;
    private static readonly double _naturalGap = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
    private static readonly double _maxExtension = UnitManager.MmToFoot(DimensionThresholds.ContourRayMaxExtensionMm);
    private static readonly double _minTurnSin = DimensionThresholds.ContourMinTurnSin;
    private static readonly double _maxParallelStubSin = Math.Sin(
        DimensionThresholds.ContourParallelStubMaxDeg * Math.PI / 180.0);
    private static readonly double _parallelMaxSin = Math.Sin(
        DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);

    /// <param name="ContourLines">Валидные сопряжённые стороны (чёрный).</param>
    /// <param name="HangLines">Оси висящих участков — диагностика (красный).</param>
    internal sealed record BuildResult(
        List<Line> ContourLines,
        List<Line> HangLines,
        int WallCount,
        int SourceSegmentCount,
        WallContourStats Stats);

    internal static BuildResult Build(PerimeterFindResult perimeter, View view, ILogger? logger = null)
    {
        IReadOnlyList<WallContourSourceSegment> sources = perimeter.WallContourSegments;
        int wallCount = sources.Select(segment => segment.SourceId).Distinct().Count();

        WallContourBuildResult contour = WallContourRayCloser.Close(
            sources,
            _maxExtension,
            _naturalGap,
            GeometryTolerance,
            _minTurnSin,
            _maxParallelStubSin,
            _naturalGap);

        LogHangInfo(contour.Hangs, logger);

        if (contour.FailureReason is not null)
        {
            logger?.LogWarning("Контур периметра: {Reason}", contour.FailureReason);
        }

        double elevation = view.Origin.Z;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        List<Line> contourLines = ToRevitContourLines(contour.Edges, elevation, shortCurveTolerance, logger);
        List<Line> hangLines = ToRevitHangLines(sources, contour.Hangs, elevation, shortCurveTolerance, logger);

        return new BuildResult(contourLines, hangLines, wallCount, sources.Count, contour.Stats);
    }

    private static List<Line> ToRevitContourLines(
        IReadOnlyList<WallContourEdge> edges,
        double elevation,
        double shortCurveTolerance,
        ILogger? logger)
    {
        var lines = new List<Line>(edges.Count);

        for (int index = 0; index < edges.Count; index++)
        {
            WallContourEdge edge = edges[index];

            if (!IsParallelToWall(edge))
            {
                logger?.LogWarning(
                    "Контур периметра: сторона {Index} стены {ElementId} не параллельна сохранённому направлению — пропуск",
                    index,
                    edge.SourceId);
                continue;
            }

            if (TryCreateLine(edge.Start, edge.End, elevation, shortCurveTolerance, out Line? line))
            {
                lines.Add(line!);
            }
            else
            {
                logger?.LogWarning("Контур периметра: сторона {Index} отклонена (длина/координаты) — пропуск", index);
            }
        }

        return lines;
    }

    private static bool IsParallelToWall(WallContourEdge edge)
    {
        if (edge.Kind != WallContourEdgeKind.Wall)
        {
            return true;
        }

        TopologyPoint delta = edge.End - edge.Start;
        double length = delta.Length;

        if (length <= GeometryTolerance)
        {
            return false;
        }

        return Math.Abs(edge.WallDirection.Cross(delta)) <= _parallelMaxSin * length;
    }

    private static List<Line> ToRevitHangLines(
        IReadOnlyList<WallContourSourceSegment> sources,
        IReadOnlyList<WallContourHangInfo> hangs,
        double elevation,
        double shortCurveTolerance,
        ILogger? logger)
    {
        if (hangs.Count == 0)
        {
            return [];
        }

        var hangIds = new HashSet<long>();
        foreach (WallContourHangInfo hang in hangs)
        {
            _ = hangIds.Add(hang.SourceId);
        }

        var hangLines = new List<Line>(hangIds.Count);

        foreach (WallContourSourceSegment source in sources)
        {
            if (!hangIds.Contains(source.SourceId))
            {
                continue;
            }

            if (TryCreateLine(source.Start, source.End, elevation, shortCurveTolerance, out Line? line))
            {
                hangLines.Add(line!);
            }
            else
            {
                logger?.LogWarning(
                    "Контур периметра: диагностика стены {ElementId} отклонена (длина/координаты)",
                    source.SourceId);
            }
        }

        return hangLines;
    }

    private static bool TryCreateLine(
        TopologyPoint startPoint,
        TopologyPoint endPoint,
        double elevation,
        double shortCurveTolerance,
        out Line? line)
    {
        line = null;
        var start = new XYZ(startPoint.X, startPoint.Y, elevation);
        var end = new XYZ(endPoint.X, endPoint.Y, elevation);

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

    private static void LogHangInfo(IReadOnlyList<WallContourHangInfo> hangs, ILogger? logger)
    {
        if (logger is null || hangs.Count == 0)
        {
            return;
        }

        foreach (WallContourHangInfo info in hangs)
        {
            logger.LogWarning(
                "Контур периметра: висящий {End} стены {ElementId} ({X:F0},{Y:F0}) мм, ближайшая непараллельная на {Distance:F0} мм — красная диагностика",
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
