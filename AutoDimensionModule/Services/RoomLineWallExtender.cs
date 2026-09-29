using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    // Invisible к этому шагу уже сняты.
    public static List<DimLine> Extend(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
    {
        double minHalfWidth = UnitManager.MmToFoot(DimensionThresholds.ReachMinWidthMm) / 2.0;
        double maxReach = UnitManager.MmToFoot(DimensionThresholds.ReachMaxMm);
        double gridPast = UnitManager.MmToFoot(DimensionThresholds.GridPastAxisMm);
        var finishTargets = new RoomHoleGridReach.HoleTargets(holeTargets.Grids, wallAxes);
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            if (line.Weight is not (
                BoundaryWeight.RoomHole
                or BoundaryWeight.Insulation
                or BoundaryWeight.Brickwork
                or BoundaryWeight.Auxiliary))
            {
                extended.Add(line);
                continue;
            }

            (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
                line.Span,
                line.Weight == BoundaryWeight.RoomHole ? holeTargets : finishTargets,
                minHalfWidth,
                maxReach,
                gridPast);
            extended.Add(WithReachHosts(
                MoveEnds(line, min.Distance, max.Distance, holeTargets.Walls), min.HostId, max.HostId));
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

    // Оси стен активного вида для дотяга: любая LocationCurve тесселируется (дуга — несколько осей).
    // Толщину коллектор не фильтрует: дотяг сам берёт стену не тоньше ReachMinWidthMm.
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

