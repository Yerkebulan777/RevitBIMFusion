using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    public static List<DimLine> ExtendLinesToWallsAndGrids(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<PlanWallAxes.Axis> grids,
        DimLineContext context)
    {
        RoomLineReach.Limits limits = RoomLineReach.Limits.FromThresholds();
        var targets = new RoomLineReach.ReachTargets(grids, context.WallAxes);
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            if (!RoomLineReach.CanExtend(line))
            {
                LogExtension(line, "none noweight " + line.Weight);
                extended.Add(line);
                continue;
            }

            (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, limits);
            (moved, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(line, moved, context.RoomOutlines);
            string outcome = hosts.Count == 0 ? "none nomatch" : "+" + string.Join(",", hosts.OrderBy(static id => id));
            if (entered.Count > 0)
            {
                // One row per line: the reach outcome and the rooms the tail entered.
                outcome += " room +" + string.Join(",", entered.Select(static room => ElementIdHelper.GetRaw(room.Id)));
            }

            LogExtension(line, outcome);
            extended.Add(context.PrepareAndScoreLine(WithReachHosts(moved, hosts)));
        }

        return extended;
    }

    private static void LogExtension(DimLine line, string outcome)
    {
        if (line.TraceId != 0)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Extend, "#" + line.TraceId + " reach " + outcome);
        }
    }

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

    internal static List<PlanWallAxes.Axis> CollectWallAxes(View view, double cutZ, double? clearanceCutZ, out List<PlanWallAxes.Axis> clearance)
    {
        var axes = new List<PlanWallAxes.Axis>();
        clearance = [];
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            if (element is not Wall wall || wall.Location is not LocationCurve { Curve: Curve curve })
            {
                continue;
            }

            bool includeAxis = !BoundaryWeightResolver.IsCurtain(wall) && !BoundaryWeightResolver.IsThinWall(wall);
            BoundingBoxXYZ? box = clearanceCutZ.HasValue ? wall.get_BoundingBox(view) : null;
            bool includeClearance = box is not null && clearanceCutZ >= box.Min.Z && clearanceCutZ <= box.Max.Z;
            if (!includeAxis && !includeClearance)
            {
                continue;
            }
            double halfWidth = includeAxis ? wall.Width / 2.0 : 0;

            foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(curve, shortCurveTolerance))
            {
                using var segment = Line.CreateBound(start, end);
                if (includeAxis && RoomHoleTargetCollector.TryCreate(
                    segment, halfWidth, cutZ, ElementIdHelper.GetRaw(wall.Id), out PlanWallAxes.Axis target))
                {
                    axes.Add(target);
                }
                if (includeClearance && RoomHoleTargetCollector.TryCreate(
                    segment, 0, clearanceCutZ!.Value, ElementIdHelper.GetRaw(wall.Id), out PlanWallAxes.Axis obstacle))
                {
                    clearance.Add(obstacle);
                }
            }
        }

        return axes;
    }
}

