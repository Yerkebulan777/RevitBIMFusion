using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    public static List<DimLine> Extend(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> grids,
        DimLineContext context)
    {
        RoomLineReach.Limits limits = RoomLineReach.Limits.Current();
        var targets = new RoomHoleGridReach.HoleTargets(grids, context.WallAxes);
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            if (!RoomLineReach.Reaches(line))
            {
                extended.Add(line);
                continue;
            }

            (DimLine moved, List<long> hosts) = RoomLineReach.Resolve(line, targets, context.WallAxes, limits);

            // Концы сдвинули пробы зазора и список Id: вес, зазоры, свои стены, счёт и плотность — сразу, до следующего этапа.
            extended.Add(context.Fresh(WithReachHosts(moved, hosts)));
        }

        return extended;
    }

    // Квадрат на оси цели — в уникальные BoundaryElementId. Reference читает этот список.
    // У комнат Attach дописывает его в DimensionElementIds вместе с полосой Outline.
    private static DimLine WithReachHosts(DimLine line, List<long> hosts)
    {
        var elementIds = new HashSet<ElementId>();
        var witnesses = new SortedSet<long>(line.DimensionElementIds);
        foreach (long host in hosts)
        {
            elementIds.Add(ElementIdHelper.Create(host));
            witnesses.Add(host);
        }

        if (elementIds.Count == 0)
        {
            return line;
        }

        DimLine adopted = line.WithAdopted(elementIds, "reach");
        return witnesses.Count == line.DimensionElementIds.Count
            ? adopted
            : adopted with { DimensionElementIds = [.. witnesses] };
    }

    // Оси стен активного вида для дотягивания: любая LocationCurve тесселируется (дуга — несколько осей).
    // Толщину коллектор не фильтрует: дотягивание само берёт стену не тоньше ReachMinWidthMm.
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

