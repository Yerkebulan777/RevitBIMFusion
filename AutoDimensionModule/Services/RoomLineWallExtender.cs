using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private static double HoleWallHalfWidthFt =>
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleReachMinWidthMm) / 2.0;
    private static double OpenEndFt =>
        UnitManager.MmToFoot(DimensionThresholds.ExtendOpenEndMm);

    // Invisible к этому шагу уже сняты.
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
                double holeReach = line.Length * DimensionThresholds.RoomHoleReachLengthFactor;
                (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
                    SpanOf(line), holeTargets, HoleWallHalfWidthFt, holeReach, OpenEndFt);
                extended.Add(MoveEnds(line, min.Distance, max.Distance, holeTargets.Walls));
                continue;
            }

            if (WallReachOf(line.Weight) is not { } reach)
            {
                extended.Add(line);
                continue;
            }

            RoomLineCornerJoin.AxisSpan span = SpanOf(line);
            double maxReach = line.Length * reach.LengthFactor;
            double pastCenter = UnitManager.MmToFoot(reach.PastCenterMm);
            double minHalfWidth = UnitManager.MmToFoot(reach.MinWidthMm) / 2.0;
            double Reach(double along, XYZ ray) => RoomHoleGridReach.WallOrGridReach(
                span, along, ray, wallAxes, holeTargets.Grids, minHalfWidth, maxReach, pastCenter, OpenEndFt);
            extended.Add(MoveEnds(
                line,
                Reach(line.AlongMin, line.Direction.Negate()),
                Reach(line.AlongMax, line.Direction),
                holeTargets.Walls));
        }

        return extended;
    }

    // Пробы WallGapMm стоят от AlongMin с шагом 1500 мм, поэтому любой дотяг концов их сдвигает.
    private static DimLine MoveEnds(
        DimLine line, double minReach, double maxReach, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        double alongMin = line.AlongMin - minReach;
        double alongMax = line.AlongMax + maxReach;
        DimLine moved = line with
        {
            AlongMin = alongMin,
            AlongMax = alongMax,
            Geometry = line.Geometry is null
                ? null
                : CanonicalLineBuilder.Build(
                    line.Direction,
                    line.Perpendicular,
                    alongMin,
                    alongMax,
                    line.PerpOffset,
                    line.Geometry.GetEndPoint(0).Z),
        };
        return RoomHolePairResolver.Measure(moved, walls);
    }

    // Один разбор веса: доля длины, проход за ось, минимальная толщина стены.
    private readonly record struct WallReach(double LengthFactor, double PastCenterMm, double MinWidthMm);

    private static WallReach? WallReachOf(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => new(
            DimensionThresholds.InsulationReachLengthFactor,
            DimensionThresholds.InsulationReachPastCenterMm,
            DimensionThresholds.InsulationReachMinWidthMm),
        BoundaryWeight.Brickwork => new(
            DimensionThresholds.BrickworkReachLengthFactor,
            DimensionThresholds.BrickworkReachPastCenterMm,
            DimensionThresholds.BrickworkReachMinWidthMm),
        BoundaryWeight.Auxiliary => new(
            DimensionThresholds.AuxiliaryReachLengthFactor,
            DimensionThresholds.AuxiliaryReachPastCenterMm,
            DimensionThresholds.AuxiliaryReachMinWidthMm),
        _ => null,
    };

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
                if (RoomHoleTargetCollector.TryCreate(segment, halfWidth, cutZ, out RoomHoleGridReach.Axis target))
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

