using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private static readonly double HoleWallHalfWidthFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleReachMinWidthMm) / 2.0;
    private static readonly double GridPriorityFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridPriorityMm);

    // До общего merge. Invisible без дотяга.
    public static List<DimLine> Extend(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
    {
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            if (line.Weight == BoundaryWeight.RoomHole)
            {
                (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
                    SpanOf(line), holeTargets, HoleWallHalfWidthFt, GridPriorityFt);
                extended.Add(MoveEnds(line, min.Distance, max.Distance, holeTargets.Walls));
                continue;
            }

            if (MinHalfWidth(line.Weight) is not { } minHalfWidth)
            {
                extended.Add(line);
                continue;
            }

            RoomLineCornerJoin.AxisSpan span = SpanOf(line);
            double cap = (line.AlongMax - line.AlongMin) * DimensionThresholds.WallReachLengthFactor;
            extended.Add(MoveEnds(
                line,
                Capped(RoomHoleGridReach.NearestWallReach(span, line.AlongMin, line.Direction.Negate(), wallAxes, minHalfWidth), cap),
                Capped(RoomHoleGridReach.NearestWallReach(span, line.AlongMax, line.Direction, wallAxes, minHalfWidth), cap),
                holeTargets.Walls));
        }

        return extended;
    }

    // Одинаковый дотяг обоих концов не двигает середину, зазор тот же.
    private static DimLine MoveEnds(
        DimLine line, double minReach, double maxReach, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        DimLine moved = line with
        {
            AlongMin = line.AlongMin - minReach,
            AlongMax = line.AlongMax + maxReach,
        };
        return minReach == maxReach ? moved : RoomHolePairResolver.Measure(moved, walls);
    }

    private static double? MinHalfWidth(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => HalfWidth(DimensionThresholds.InsulationReachMinWidthMm),
        BoundaryWeight.Brickwork => HalfWidth(DimensionThresholds.BrickworkReachMinWidthMm),
        BoundaryWeight.Auxiliary => HalfWidth(DimensionThresholds.AuxiliaryReachMinWidthMm),
        _ => null,
    };

    private static double HalfWidth(double widthMm) => UnitManager.MmToFoot(widthMm) / 2.0;

    private static double Capped(double? reach, double cap) =>
        reach is { } distance && distance <= cap ? distance : 0;

    // Коллекция осей стен активного вида для дотяга.
    // Тесселяция вместо ветвления Line/Arc — единый путь без спецкейса для дуговых стен.
    // Толщину коллектор не фильтрует: дотяг сам берёт стену толще порога своего веса.
    // CollectWallAxes тесселирует любую LocationCurve: прямая — одна ось, дуговая — несколько.
    // Id размеров эту коллекцию больше не используют — временный Outline по снимку вида.
    internal static List<RoomHoleGridReach.Axis> CollectWallAxes(View view, double cutZ)
    {
        var axes = new List<RoomHoleGridReach.Axis>();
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
                    axes.Add(RoomHoleTargetCollector.ToReachAxis(target));
                }
            }
        }

        return axes;
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(DimLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
}

