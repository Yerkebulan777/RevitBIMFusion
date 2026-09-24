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
            if (line.Segments.Count > 0 && line.Weight == BoundaryWeight.RoomHole)
            {
                (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
                    SpanOf(line), holeTargets, HoleWallHalfWidthFt, ReachMaxFt(line), OpenEndFt);
                extended.Add(MoveEnds(line, min.Distance, max.Distance, holeTargets.Walls));
                continue;
            }

            if (ReachHalfWidth(line) is not { } minHalfWidth)
            {
                extended.Add(line);
                continue;
            }

            RoomLineCornerJoin.AxisSpan span = SpanOf(line);
            double maxReach = ReachMaxFt(line);
            double Reach(double along, XYZ ray) => RoomHoleGridReach.WallOrGridReach(
                span, along, ray, wallAxes, holeTargets.Grids, minHalfWidth, maxReach, OpenEndFt);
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

    private static double ReachMaxFt(DimLine line) =>
        line.Length * (line.Segments.Count == 0
            ? DimensionThresholds.AuxiliaryReachLengthFactor
            : line.Weight switch
            {
                BoundaryWeight.Insulation => DimensionThresholds.InsulationReachLengthFactor,
                BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleReachLengthFactor,
                BoundaryWeight.Brickwork => DimensionThresholds.BrickworkReachLengthFactor,
                BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryReachLengthFactor,
                _ => 0,
            });

    // Периметр без сегментов: тот же дотяг, что у вспомогательной стены.
    private static double? ReachHalfWidth(DimLine line) =>
        line.Segments.Count == 0
            ? HalfWidth(DimensionThresholds.AuxiliaryReachMinWidthMm)
            : MinHalfWidth(line.Weight);

    private static double? MinHalfWidth(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => HalfWidth(DimensionThresholds.InsulationReachMinWidthMm),
        BoundaryWeight.Brickwork => HalfWidth(DimensionThresholds.BrickworkReachMinWidthMm),
        BoundaryWeight.Auxiliary => HalfWidth(DimensionThresholds.AuxiliaryReachMinWidthMm),
        _ => null,
    };

    private static double HalfWidth(double widthMm) => UnitManager.MmToFoot(widthMm) / 2.0;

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

