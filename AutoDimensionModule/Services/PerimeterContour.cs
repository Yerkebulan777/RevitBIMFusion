using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Контур периметра: одна точка входа для всего пайплайна построения debug-контура.
/// Слитие коллинеарных осей → сопряжение углов → Revit-линии. Ранее та же цепочка была
/// разбросана по <c>PerimeterElementFinder</c> (merge, шаг 1) и <c>PerimeterContourBuilder</c>
/// (close + Line, шаг 1c) с дублированным переводом мм→фут и 7 позиционными порогами.
/// </summary>
internal static class PerimeterContour
{
    private const double GeometryTolerance = 1e-9;

    /// <summary>Все пороги контура в футах/sin — единственное место перевода мм→фут.</summary>
    private static readonly PerimeterContourThresholds Thresholds = new();

    /// <param name="ContourLines">Валидные сопряжённые стороны (чёрный).</param>
    /// <param name="HangLines">Оси висящих участков — диагностика (красный).</param>
    internal sealed record BuildResult(
        List<Line> ContourLines,
        List<Line> HangLines,
        int WallCount,
        int SourceSegmentCount,
        int ColumnAxisInputCount,
        WallContourStats Stats);

    /// <summary>
    /// Строит debug-контур из сырых (не слитых) осевых участков стен и осей колонн:
    /// merge коллинеарных → сопряжение углов → Revit-линии.
    /// </summary>
    internal static BuildResult Build(
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> rawColumnAxisSegments,
        View view,
        ILogger? logger = null)
    {
        // 1. Дуговые стены → описанные прямые стороны (угол по касательным / полупрямоугольник).
        //    До merge: стороны угловой дуги коллинеарны примыкающим стенам и сливаются с ними.
        IReadOnlyList<WallContourSourceSegment> boxedWallSegments = WallContourCurveBoxer.BoxCurvedRuns(
            rawWallSegments,
            Thresholds.CollinearPerp,
            Thresholds.MinTurnSin,
            GeometryTolerance);

        LogBoxedCurves(rawWallSegments, boxedWallSegments, logger);

        // 2. Слияние коллинеарных осей стен и колонн (перенесено из PerimeterElementFinder).
        //    Δperp — ContourCollinearPerpMm; вдоль оси — ContourCollinearGapMm (мост через колонну).
        IReadOnlyList<WallContourSourceSegment> sources = MergeContourSegments(boxedWallSegments, rawColumnAxisSegments);
        int wallCount = sources.Select(segment => segment.SourceId).Distinct().Count();

        LogAbsorbedWallIds(rawWallSegments, sources, logger);

        // 3. Сопряжение углов: ориентация → попарные пересечения → рёбра + висящие концы.
        WallContourBuildResult contour = WallContourRayCloser.Close(
            sources,
            Thresholds.MaxExtension,
            Thresholds.NaturalGap,
            GeometryTolerance,
            Thresholds.MinTurnSin,
            Thresholds.MaxParallelStubSin,
            Thresholds.NaturalGap);

        LogHangInfo(contour.Hangs, logger);
        LogDroppedInfo(contour.Dropped, logger);

        var columnIds = new HashSet<long>(rawColumnAxisSegments.Select(segment => segment.SourceId));
        var arcIds = new HashSet<long>(
            sources
                .GroupBy(segment => segment.SourceId)
                .Where(group => group.Count() >= 2)
                .Select(group => group.Key));
        var droppedIds = new HashSet<long>(contour.Dropped.Select(info => info.SourceId));
        var blackStartIds = new HashSet<long>(
            contour.Edges
                .Where(edge => edge.Kind == WallContourEdgeKind.Wall)
                .Select(edge => edge.SourceId));

        // 3a. Прямые чёрные фасады (разрыв у дуги) → 3b. tip-stitch ray по всем non-Dropped.
        contour = TryStitchFallback(
                   contour,
                   sources
                       .Where(source =>
                           blackStartIds.Contains(source.SourceId)
                           && !droppedIds.Contains(source.SourceId)
                           && !columnIds.Contains(source.SourceId)
                           && !arcIds.Contains(source.SourceId))
                       .ToList(),
                   Thresholds.FacadeExtendMax,
                   "facade-extend",
                   logger)
               ?? contour;

        contour = TryStitchFallback(
                   contour,
                   sources.Where(source => !droppedIds.Contains(source.SourceId)).ToList(),
                   Thresholds.MaxExtension,
                   "tip-stitch",
                   logger)
               ?? contour;

        if (contour.FailureReason is not null)
        {
            logger?.LogWarning("Контур периметра: {Reason}", contour.FailureReason);
        }

        // 4. Revit-линии (валидные стороны + оси висящих участков).
        //    Дуга (несколько хорд одного id) и оси колонн — не красная диагностика.
        double elevation = view.Origin.Z;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        List<Line> contourLines = ToRevitContourLines(contour.Edges, elevation, shortCurveTolerance, logger);
        IReadOnlyList<WallContourHangInfo> drawableHangs = contour.Hangs
            .Where(hang => !columnIds.Contains(hang.SourceId) && !arcIds.Contains(hang.SourceId))
            .ToList();
        List<Line> hangLines = ToRevitHangLines(sources, drawableHangs, elevation, shortCurveTolerance, logger);

        return new BuildResult(contourLines, hangLines, wallCount, sources.Count, rawColumnAxisSegments.Count, contour.Stats);
    }

    /// <summary>При незамкнутом Close — один TryStitch; успех подменяет Edges/Hangs, сохраняя Dropped/Stats.</summary>
    private static WallContourBuildResult? TryStitchFallback(
        WallContourBuildResult contour,
        IReadOnlyList<WallContourSourceSegment> stitchSources,
        double maxExtension,
        string label,
        ILogger? logger)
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
            preferredStartIds = new HashSet<long>(stitchSources.Select(source => source.SourceId));
        }

        WallContourBuildResult? stitched = WallContourTipStitcher.TryStitch(
            stitchSources,
            maxExtension,
            GeometryTolerance,
            preferredStartIds,
            Thresholds.MinTurnSin);

        if (stitched is null)
        {
            return null;
        }

        logger?.LogInformation(
            "Контур периметра: {Label} замкнул контур (Close: {Reason})",
            label,
            contour.FailureReason);
        return stitched with { Dropped = contour.Dropped, Stats = contour.Stats };
    }

    private static IReadOnlyList<WallContourSourceSegment> MergeContourSegments(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments)
    {
        if (wallSegments.Count == 0 && columnAxisSegments.Count == 0)
        {
            return [];
        }

        var combined = new List<WallContourSourceSegment>(wallSegments.Count + columnAxisSegments.Count);
        combined.AddRange(wallSegments);
        combined.AddRange(columnAxisSegments);

        return WallContourSegmentMerger.MergeCollinearOverlapping(
            combined,
            Thresholds.CollinearPerp,
            Thresholds.CollinearGap,
            GeometryTolerance);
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

        return Math.Abs(edge.WallDirection.Cross(delta)) <= Thresholds.ParallelMaxSin * length;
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

    /// <summary>DBG: id стен, потерянные при слиянии коллинеарных участков (survivor — самый длинный в слое).</summary>
    private static void LogAbsorbedWallIds(
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> mergedSegments,
        ILogger? logger)
    {
        if (logger is null || rawWallSegments.Count == 0)
        {
            return;
        }

        var survivorIds = new HashSet<long>(mergedSegments.Select(segment => segment.SourceId));

        foreach (long wallId in rawWallSegments.Select(segment => segment.SourceId).Distinct())
        {
            if (!survivorIds.Contains(wallId))
            {
                logger.LogDebug(
                    "Контур периметра: стена {ElementId} поглощена коллинеарным merge — id не сохранён в итоговом сегменте (слита с более длинной соседней стеной той же линии)",
                    wallId);
            }
        }
    }

    /// <summary>DBG: дуговые стены, заменённые описанными прямыми сторонами (шаг 1).</summary>
    private static void LogBoxedCurves(
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> boxedWallSegments,
        ILogger? logger)
    {
        if (logger is null || rawWallSegments.Count == 0)
        {
            return;
        }

        Dictionary<long, int> before = CountSegmentsBySource(rawWallSegments);
        Dictionary<long, int> after = CountSegmentsBySource(boxedWallSegments);

        foreach (KeyValuePair<long, int> pair in before)
        {
            if (pair.Value < 2 || !after.TryGetValue(pair.Key, out int boxed) || boxed == pair.Value)
            {
                continue;
            }

            string shape = boxed switch
            {
                1 => "хорда",
                2 => "угол по касательным",
                _ => "полупрямоугольник"
            };

            logger.LogDebug(
                "Контур периметра: дуга {ElementId} — {Before} хорд → {Shape} ({After} стороны)",
                pair.Key,
                pair.Value,
                shape,
                boxed);
        }
    }

    private static Dictionary<long, int> CountSegmentsBySource(IReadOnlyList<WallContourSourceSegment> segments)
    {
        var counts = new Dictionary<long, int>();

        foreach (WallContourSourceSegment segment in segments)
        {
            _ = counts.TryGetValue(segment.SourceId, out int count);
            counts[segment.SourceId] = count + 1;
        }

        return counts;
    }

    private static void LogDroppedInfo(IReadOnlyList<WallContourDroppedInfo> dropped, ILogger? logger)
    {
        if (logger is null || dropped.Count == 0)
        {
            return;
        }

        foreach (WallContourDroppedInfo info in dropped)
        {
            logger.LogDebug(
                "Контур периметра: стена {ElementId} отброшена до сопряжения углов — {Reason}",
                info.SourceId,
                info.Reason);
        }
    }

    private static void LogHangInfo(IReadOnlyList<WallContourHangInfo> hangs, ILogger? logger)
    {
        if (logger is null || hangs.Count == 0)
        {
            return;
        }

        foreach (WallContourHangInfo info in hangs)
        {
            string reject = FormatHangReject(info);
            double distanceMm = double.IsPositiveInfinity(info.NearestNonParallelDistance)
                ? double.NaN
                : UnitManager.FootToMm(info.NearestNonParallelDistance);

            if (info.NearestNonParallelSourceId == 0)
            {
                logger.LogWarning(
                    "Контур периметра: висящий {End} стены {ElementId} ({X:F0},{Y:F0}) мм — {Reject} — красная диагностика",
                    info.IsStartEnd ? "start" : "end",
                    info.SourceId,
                    UnitManager.FootToMm(info.EndPoint.X),
                    UnitManager.FootToMm(info.EndPoint.Y),
                    reject);
                continue;
            }

            logger.LogWarning(
                "Контур периметра: висящий {End} стены {ElementId} ({X:F0},{Y:F0}) мм, ближайшая непараллельная стена {NeighborId} на {Distance:F0} мм — {Reject} — красная диагностика",
                info.IsStartEnd ? "start" : "end",
                info.SourceId,
                UnitManager.FootToMm(info.EndPoint.X),
                UnitManager.FootToMm(info.EndPoint.Y),
                info.NearestNonParallelSourceId,
                distanceMm,
                reject);
        }
    }

    private static string FormatHangReject(WallContourHangInfo info)
    {
        double? selfMm = info.SelfAlong is null ? null : UnitManager.FootToMm(info.SelfAlong.Value);
        double? otherMm = info.OtherAlong is null ? null : UnitManager.FootToMm(info.OtherAlong.Value);
        double? otherLenMm = info.OtherLength is null ? null : UnitManager.FootToMm(info.OtherLength.Value);

        return info.RejectKind switch
        {
            WallContourHangRejectKind.NoNonParallel => "нет непараллельной оси (|sin|)",
            WallContourHangRejectKind.NoIntersection => "нет пересечения прямых",
            WallContourHangRejectKind.SelfOutsideBand =>
                $"вне band своей оси (param={selfMm:F0} мм)",
            WallContourHangRejectKind.OtherOutsideBand =>
                $"вне band чужой оси (param={otherMm:F0} мм, L={otherLenMm:F0} мм)",
            WallContourHangRejectKind.SelfNotEndpoint =>
                $"не торец своей оси (param={selfMm:F0} мм)",
            WallContourHangRejectKind.OtherNotEndpoint =>
                $"mid чужой оси (param={otherMm:F0} мм, L={otherLenMm:F0} мм)",
            WallContourHangRejectKind.ValidButUnassigned =>
                $"угол валиден, но не назначен (self={selfMm:F0}, other={otherMm:F0} мм)",
            _ => info.RejectKind.ToString()
        };
    }

    /// <summary>
    /// Пороги контура в рабочих единицах (футы/sin). Единственное место перевода мм→фут;
    /// источник чисел — <see cref="DimensionThresholds"/>. Заменяет прежние 7 позиционных
    /// аргументов <c>WallContourRayCloser.Close</c> и дублированный перевод в PerimeterElementFinder.
    /// </summary>
    private sealed record PerimeterContourThresholds
    {
        internal double NaturalGap { get; } = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
        internal double CollinearPerp { get; } = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
        internal double CollinearGap { get; } = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearGapMm);
        internal double MaxExtension { get; } = UnitManager.MmToFoot(DimensionThresholds.ContourRayMaxExtensionMm);
        internal double FacadeExtendMax { get; } = UnitManager.MmToFoot(DimensionThresholds.ContourFacadeExtendMaxMm);
        internal double MinTurnSin { get; } = DimensionThresholds.ContourMinTurnSin;
        internal double MaxParallelStubSin { get; } = Math.Sin(DimensionThresholds.ContourParallelStubMaxDeg * Math.PI / 180.0);
        internal double ParallelMaxSin { get; } = Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);
    }
}
