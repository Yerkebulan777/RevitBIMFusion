using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Смещение чёрного debug-контура периметра наружу на <see cref="DimensionThresholds.PerimeterOffsetMm"/>.
/// Компоненты: <see cref="PlanarMath.OrderContiguousComponents"/>; цикл/цепочка ≥2 — CreateOffset + углы;
/// одиночки — без офсета.
/// </summary>
internal static class PerimeterContourOffset
{
    private const double IntersectionTolerance = 1e-9;

    /// <summary>Возвращает линии для отрисовки: офсетнутые компоненты + исходные одиночки.</summary>
    internal static List<Line> Apply(IReadOnlyList<Line> contourLines, ILogger? logger = null)
    {
        if (contourLines is null || contourLines.Count == 0)
        {
            return [];
        }

        double offsetDistance = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        double endpointGap = UnitManager.MmToFoot(DimensionThresholds.EndpointGapMm);
        XYZ normal = XYZ.BasisZ;

        List<PlanarSegment> planar = [.. contourLines.Select(ToPlanar)];
        TopologyPoint centroid = ComputeCentroid(planar);
        List<List<ContiguousSegmentPlacement>> components = PlanarMath.OrderContiguousComponents(planar, endpointGap);

        var result = new List<Line>(contourLines.Count);
        int offsetComponents = 0;
        int passthrough = 0;

        foreach (List<ContiguousSegmentPlacement> component in components)
        {
            if (component.Count < 2)
            {
                result.Add(contourLines[component[0].Index]);
                passthrough++;
                continue;
            }

            List<Line> ordered = OrientLines(contourLines, component);
            bool closed = IsClosed(ordered, endpointGap);

            if (closed && ordered.Count < 3)
            {
                result.AddRange(ordered);
                passthrough++;
                continue;
            }

            double signedDistance = ResolveSignedDistance(ordered, closed, offsetDistance, normal, centroid);
            if (!TryCreateOffsetLines(ordered, signedDistance, normal, logger, out List<Line> offsetLines))
            {
                result.AddRange(ordered);
                passthrough++;
                continue;
            }

            result.AddRange(TrimCorners(offsetLines, closed, logger));
            offsetComponents++;
        }

        logger?.LogInformation(
            "Шаг 1c offset: сторон={Sides}, компонент={Components}, офсетнуто={OffsetComponents}, безОфсета={Passthrough}, dist={DistanceMm} мм",
            contourLines.Count,
            components.Count,
            offsetComponents,
            passthrough,
            DimensionThresholds.PerimeterOffsetMm);

        return result;
    }

    private static List<Line> OrientLines(IReadOnlyList<Line> sources, List<ContiguousSegmentPlacement> component)
    {
        var ordered = new List<Line>(component.Count);

        foreach (ContiguousSegmentPlacement placement in component)
        {
            Line source = sources[placement.Index];
            ordered.Add(placement.Reversed
                ? Line.CreateBound(source.GetEndPoint(1), source.GetEndPoint(0))
                : source);
        }

        return ordered;
    }

    private static bool IsClosed(IReadOnlyList<Line> ordered, double endpointGap)
    {
        if (ordered.Count < 3)
        {
            return false;
        }

        XYZ firstStart = ordered[0].GetEndPoint(0);
        XYZ lastEnd = ordered[^1].GetEndPoint(1);
        return firstStart.DistanceTo(lastEnd) <= endpointGap;
    }

    private static double ResolveSignedDistance(
        IReadOnlyList<Line> ordered,
        bool closed,
        double distance,
        XYZ normal,
        TopologyPoint centroid)
    {
        if (closed)
        {
            try
            {
                var loop = new CurveLoop();
                foreach (Line line in ordered)
                {
                    loop.Append(line);
                }

                return loop.IsCounterclockwise(normal) ? distance : -distance;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                // Зазор на стыке больше допуска CurveLoop — знак по центроиду.
            }
        }

        return SignedDistanceByCentroid(ordered[0], distance, normal, centroid);
    }

    /// <summary>
    /// Выбирает знак CreateOffset так, чтобы midpoint смещённой стороны был дальше от центроида.
    /// </summary>
    private static double SignedDistanceByCentroid(Line sample, double distance, XYZ normal, TopologyPoint centroid)
    {
        XYZ mid = Midpoint(sample);
        var midPlanar = new TopologyPoint(mid.X, mid.Y);
        double baseDist = midPlanar.DistanceTo(centroid);

        if (TryOffsetLine(sample, distance, normal, out Line? positive) && positive is not null
            && new TopologyPoint(Midpoint(positive).X, Midpoint(positive).Y).DistanceTo(centroid) > baseDist)
        {
            return distance;
        }

        if (TryOffsetLine(sample, -distance, normal, out Line? negative) && negative is not null
            && new TopologyPoint(Midpoint(negative).X, Midpoint(negative).Y).DistanceTo(centroid) > baseDist)
        {
            return -distance;
        }

        return distance;
    }

    private static bool TryCreateOffsetLines(
        IReadOnlyList<Line> ordered,
        double signedDistance,
        XYZ normal,
        ILogger? logger,
        out List<Line> offsetLines)
    {
        offsetLines = new List<Line>(ordered.Count);

        for (int index = 0; index < ordered.Count; index++)
        {
            if (!TryOffsetLine(ordered[index], signedDistance, normal, out Line? offsetLine) || offsetLine is null)
            {
                logger?.LogWarning(
                    "Контур offset: CreateOffset стороны {Index} не дал Line — компонент без офсета",
                    index);
                offsetLines = [];
                return false;
            }

            offsetLines.Add(offsetLine);
        }

        return true;
    }

    private static bool TryOffsetLine(Line line, double signedDistance, XYZ normal, out Line? offsetLine)
    {
        offsetLine = null;

        try
        {
            Curve? offsetCurve = line.CreateOffset(signedDistance, normal);
            if (offsetCurve is Line result)
            {
                offsetLine = result;
                return true;
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            return false;
        }

        return false;
    }

    private static List<Line> TrimCorners(IReadOnlyList<Line> offsetLines, bool closed, ILogger? logger)
    {
        int count = offsetLines.Count;
        var trimmed = new List<Line>(count);
        double elevation = offsetLines[0].GetEndPoint(0).Z;

        for (int index = 0; index < count; index++)
        {
            Line current = offsetLines[index];
            XYZ start = current.GetEndPoint(0);
            XYZ end = current.GetEndPoint(1);

            bool hasPrevious = closed || index > 0;
            bool hasNext = closed || index < count - 1;

            if (hasPrevious)
            {
                Line previous = offsetLines[(index - 1 + count) % count];
                if (TryIntersection(previous, current, elevation, out XYZ corner))
                {
                    start = corner;
                }
                else
                {
                    logger?.LogWarning("Контур offset: нет пересечения prev×current у стороны {Index}", index);
                }
            }

            if (hasNext)
            {
                Line next = offsetLines[(index + 1) % count];
                if (TryIntersection(current, next, elevation, out XYZ corner))
                {
                    end = corner;
                }
                else
                {
                    logger?.LogWarning("Контур offset: нет пересечения current×next у стороны {Index}", index);
                }
            }

            if (start.DistanceTo(end) < IntersectionTolerance)
            {
                logger?.LogWarning("Контур offset: сторона {Index} выродилась после trim — пропуск", index);
                continue;
            }

            try
            {
                trimmed.Add(Line.CreateBound(start, end));
            }
            catch (Autodesk.Revit.Exceptions.ArgumentsInconsistentException)
            {
                logger?.LogWarning("Контур offset: CreateBound стороны {Index} отклонён — пропуск", index);
            }
        }

        return trimmed;
    }

    private static bool TryIntersection(Line left, Line right, double elevation, out XYZ point)
    {
        TopologyPoint? hit = PlanarMath.LineIntersection(
            ToTopology(left.GetEndPoint(0)),
            ToTopology(left.Direction),
            ToTopology(right.GetEndPoint(0)),
            ToTopology(right.Direction),
            IntersectionTolerance);

        if (hit is null)
        {
            point = XYZ.Zero;
            return false;
        }

        point = new XYZ(hit.Value.X, hit.Value.Y, elevation);
        return true;
    }

    private static TopologyPoint ComputeCentroid(IReadOnlyList<PlanarSegment> segments)
    {
        double sumX = 0;
        double sumY = 0;
        int count = 0;

        foreach (PlanarSegment segment in segments)
        {
            sumX += segment.Start.X + segment.End.X;
            sumY += segment.Start.Y + segment.End.Y;
            count += 2;
        }

        return count == 0 ? new TopologyPoint(0, 0) : new TopologyPoint(sumX / count, sumY / count);
    }

    private static PlanarSegment ToPlanar(Line line) =>
        new(ToTopology(line.GetEndPoint(0)), ToTopology(line.GetEndPoint(1)));

    private static TopologyPoint ToTopology(XYZ point) => new(point.X, point.Y);

    private static XYZ Midpoint(Line line) => (line.GetEndPoint(0) + line.GetEndPoint(1)) * 0.5;
}
