using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private static double HoleWallHalfWidthFt => HalfWidth(DimensionThresholds.RoomHoleReachMinWidthMm);
    private static double HalfWidth(double widthMm) => UnitManager.MmToFoot(widthMm) / 2.0;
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
                    line.Span, holeTargets, HoleWallHalfWidthFt, holeReach, OpenEndFt);
                extended.Add(WithReachHosts(
                    MoveEnds(line, min.Distance, max.Distance, holeTargets.Walls), min.HostId, max.HostId));
                continue;
            }

            if (WallReachOf(line.Weight) is not { } reach)
            {
                extended.Add(line);
                continue;
            }

            RoomLineCornerJoin.AxisSpan span = line.Span;
            double maxReach = line.Length * reach.LengthFactor;
            double pastCenter = UnitManager.MmToFoot(reach.PastCenterMm);
            double minHalfWidth = HalfWidth(reach.MinWidthMm);
            RoomHoleGridReach.Reach Reach(double along, XYZ ray) => RoomHoleGridReach.WallOrGridReach(
                span, along, ray, wallAxes, holeTargets.Grids, minHalfWidth, maxReach, pastCenter, OpenEndFt);
            RoomHoleGridReach.Reach minEnd = Reach(line.AlongMin, line.Direction.Negate());
            RoomHoleGridReach.Reach maxEnd = Reach(line.AlongMax, line.Direction);
            extended.Add(WithReachHosts(
                MoveEnds(line, minEnd.Distance, maxEnd.Distance, holeTargets.Walls), minEnd.HostId, maxEnd.HostId));
        }

        return extended;
    }

    // Пробы WallGapMm стоят на стыках равных частей около шага, поэтому любой дотяг концов их сдвигает.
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

    // Цели обоих концов — в уникальные BoundaryElementId. Reference читает этот список.
    // У комнат Attach дописывает его в DimensionElementIds вместе с полосой Outline.
    private static DimLine WithReachHosts(DimLine line, long minHost, long maxHost)
    {
        var elementIds = new HashSet<ElementId>();
        var witnesses = new SortedSet<long>(line.DimensionElementIds);
        Add(minHost);
        Add(maxHost);
        if (elementIds.Count == 0)
        {
            return line;
        }

        DimLine adopted = line.WithAdoptedBoundaryElementIds(elementIds);
        return witnesses.Count == line.DimensionElementIds.Count
            ? adopted
            : adopted with { DimensionElementIds = [.. witnesses] };

        void Add(long host)
        {
            if (host == 0)
            {
                return;
            }

            elementIds.Add(ElementIdHelper.Create(host));
            witnesses.Add(host);
        }
    }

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

    // Оси стен активного вида для дотяга: любая LocationCurve тесселируется (дуга — несколько осей).
    // Толщину коллектор не фильтрует: дотяг сам берёт стену толще порога своего веса.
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
                if (RoomHoleTargetCollector.TryCreate(
                    segment, halfWidth, cutZ, ElementIdHelper.GetRaw(wall.Id), out RoomHoleGridReach.Axis target))
                {
                    axes.Add(target);
                }
            }
        }

        return axes;
    }
}

