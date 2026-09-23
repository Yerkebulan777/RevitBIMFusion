using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private const double ParallelEpsilon = 1e-9;
    private static readonly double GridPriorityFt = UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridPriorityMm);
    private static readonly double MinHalfWidthFt = UnitManager.MmToFoot(DimensionThresholds.WallReachMinWidthMm) / 2.0;

    // До общего merge: дотягивание концов до стены/Grid.
    // Только Insulation / RoomHole / Brickwork; Auxiliary и Invisible без дотяга
    // (их снимает отсев по длине). RoomHole — по правилам Grid-приоритета.
    // Targets собирает RoomBoundaryPipeline.Build один раз на прогон (с HolePairResolver).
    public static List<DimLine> Extend(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<AxisTarget> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
    {
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            double minReach;
            double maxReach;
            if (line.Weight == BoundaryWeight.RoomHole)
            {
                (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
                    SpanOf(line),
                    holeTargets,
                    GridPriorityFt);
                minReach = min.Distance;
                maxReach = max.Distance;
            }
            else if (line.Weight is BoundaryWeight.Insulation or BoundaryWeight.Brickwork)
            {
                (minReach, maxReach) = ResolveWallReach(line, wallAxes);
            }
            else
            {
                extended.Add(line);
                continue;
            }

            DimLine moved = line with
            {
                AlongMin = line.AlongMin - minReach,
                AlongMax = line.AlongMax + maxReach,
            };
            // Одинаковый дотяг обоих концов не двигает середину, зазор тот же.
            extended.Add(minReach == maxReach
                ? moved
                : RoomHolePairResolver.Measure(moved, holeTargets.Walls));
        }

        return extended;
    }

    private static (double MinReach, double MaxReach) ResolveWallReach(
        DimLine line, IReadOnlyList<AxisTarget> axes)
    {
        XYZ minDirection = line.Direction.Negate();
        double minReach = ResolveWallEnd(line, line.AlongMin, minDirection, axes);
        double maxReach = ResolveWallEnd(line, line.AlongMax, line.Direction, axes);
        return (minReach, maxReach);
    }

    private static double ResolveWallEnd(
        DimLine line, double along, XYZ rayDirection, IReadOnlyList<AxisTarget> axes)
    {
        RoomLineCornerJoin.AxisSpan span = SpanOf(line);
        XYZ rayOrigin = RoomLineCornerJoin.PointAt(span, along);

        double? nearest = null;

        foreach (AxisTarget axis in axes)
        {
            if (axis.HalfWidth < MinHalfWidthFt
                || !VectorHelper.IsPerpendicular(rayDirection, axis.Direction))
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                axis.Start,
                axis.Direction,
                axis.Length,
                ParallelEpsilon);

            if (distance is not null && (nearest is null || distance < nearest))
            {
                nearest = distance;
            }
        }

        // Порог дотяга — доля длины самой линии (L/2): длинная линия не тянется дальше половины себя.
        double maxReach = (line.AlongMax - line.AlongMin) * DimensionThresholds.WallReachLengthFactor;

        // Цель — ось стены, а не грань; конец уже за осью — луч мимо, конец не двигаем.
        // reach > 0 — попадание, счётчик дотянутых концов ведёт вызывающий.
        return nearest is not { } axisDistance || axisDistance > maxReach ? 0 : axisDistance;
    }

    // Коллекция осей стен активного вида для дотяга.
    // Тесселяция вместо ветвления Line/Arc — единый путь без спецкейса для дуговых стен.
    // Толщину коллектор не фильтрует: дотяг отбирает стены ≥ 100 мм сам (MinHalfWidthFt).
    // CollectWallAxes тесселирует любую LocationCurve: прямая — одна ось, дуговая — несколько.
    // Id размеров эту коллекцию больше не используют — временный Outline по снимку вида.
    internal static List<AxisTarget> CollectWallAxes(View view, double cutZ)
    {
        var axes = new List<AxisTarget>();
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            // Curtain wall не отдаёт Wall.Width (см. BoundaryWeightResolver.IsCurtain).
            if (element is not Wall wall
                || BoundaryWeightResolver.IsCurtain(wall)
                || wall.Location is not LocationCurve { Curve: Curve curve })
            {
                continue;
            }

            double halfWidth = wall.Width / 2.0;

            foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(curve, shortCurveTolerance))
            {
                var segment = Line.CreateBound(start, end);
                if (AxisTarget.TryCreate(segment, halfWidth, cutZ, out AxisTarget target))
                {
                    axes.Add(target);
                }
            }
        }

        return axes;
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(DimLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
}

