using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    public static List<DimLine> Extend(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<PlanWallAxes.Axis> grids,
        DimLineContext context)
    {
        RoomLineReach.Limits limits = RoomLineReach.Limits.Current();
        var targets = new RoomLineReach.ReachTargets(grids, context.WallAxes);
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            if (!RoomLineReach.Reaches(line))
            {
                NoteReach(line, "none noweight " + line.Weight);
                extended.Add(line);
                continue;
            }

            (DimLine moved, List<long> hosts) = RoomLineReach.Resolve(line, targets, limits);
            NoteReach(line, hosts.Count == 0 ? "none nomatch" : "+" + string.Join(",", hosts.OrderBy(static id => id)));
            (moved, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(line, moved, context.RoomOutlines);
            if (entered.Count > 0)
            {
                NoteReach(line, "tail room +" + string.Join(",", entered.Select(static room => ElementIdHelper.GetRaw(room.Id))));
            }

            // Концы сдвинули пробы зазора, список Id и помещения счёта: вес, зазоры, счёт и плотность — сразу, до следующего этапа.
            extended.Add(context.Fresh(WithReachHosts(moved, hosts)));
        }

        return extended;
    }

    // Исход дотягивания — в секцию этапа: какой Id конец подобрал и почему пусто.
    private static void NoteReach(DimLine line, string outcome)
    {
        if (line.TraceId != 0)
        {
            DimLineJournal.Note(DimLineStyles.Extend, "#" + line.TraceId + " reach " + outcome);
        }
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
    // Стены не толще WallAxisMinWidthMm отброшены; дотягивание дополнительно берёт стену не тоньше ReachMinWidthMm.
    internal static List<PlanWallAxes.Axis> CollectWallAxes(View view, double cutZ)
    {
        var axes = new List<PlanWallAxes.Axis>();
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            // Curtain wall не отдаёт Wall.Width (см. BoundaryWeightResolver.IsCurtain).
            if (element is not Wall wall
                || BoundaryWeightResolver.IsCurtain(wall)
                || BoundaryWeightResolver.IsThinWall(wall)
                || wall.Location is not LocationCurve { Curve: Curve curve })
            {
                continue;
            }

            double halfWidth = wall.Width / 2.0;

            foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(curve, shortCurveTolerance))
            {
                var segment = Line.CreateBound(start, end);
                if (RoomHoleTargetCollector.TryCreate(
                    segment, halfWidth, cutZ, ElementIdHelper.GetRaw(wall.Id), out PlanWallAxes.Axis target))
                {
                    axes.Add(target);
                }
            }
        }

        return axes;
    }
}

