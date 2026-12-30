using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Settings;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Walls;

internal static class RoomHoleTargetCollector
{
    /// <summary>The wall and obstacle axis sets of one run, named as in the glossary.</summary>
    /// <param name="WallAxes">Wall axes: non-thin, non-curtain walls at the room cut plane.</param>
    /// <param name="GapObstacles">Gap obstacles: gap walls plus column edges.</param>
    /// <param name="ShiftObstacles">Shift obstacles: gap walls plus the axes of existing dimensions.</param>
    /// <param name="ClearanceWalls">Clearance walls: walls crossing the placement cut plane plus existing dimension axes; empty when placement is off.</param>
    internal sealed record RunWallSets(
        List<PlanWallAxes.Axis> WallAxes,
        List<PlanWallAxes.Axis> GapObstacles,
        List<PlanWallAxes.Axis> ShiftObstacles,
        List<PlanWallAxes.Axis> ClearanceWalls);

    /// <param name="gapWalls">Gap walls: <see cref="CollectThickWallAxes"/>, collected once per run.</param>
    internal static RunWallSets CollectRunWallSets(
        View view, double cutZ, IReadOnlyList<PlanWallAxes.Axis> gapWalls, IReadOnlyList<PlanWallAxes.Axis> dimensionAxes, bool planning, WallStubMerge.Plan merge)
    {
        List<PlanWallAxes.Axis> wallAxes = CollectWallAxes(view, cutZ, planning, merge, out List<PlanWallAxes.Axis> clearance);
        if (planning)
        {
            clearance.AddRange(dimensionAxes);
        }

        return new RunWallSets(wallAxes, [.. gapWalls, .. CollectColumnEdges(view, cutZ)], [.. gapWalls, .. dimensionAxes], clearance);
    }

    public static List<PlanWallAxes.Axis> CollectGridAxes(View view, double cutZ)
    {
        var grids = new List<PlanWallAxes.Axis>();

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Grids]))
        {
            if (element is Grid { Curve: Line axis }
                && TryCreate(axis, halfWidth: 0, cutZ, ElementIdHelper.GetRaw(element.Id), out PlanWallAxes.Axis target))
            {
                grids.Add(target);
            }
        }

        return grids;
    }

    /// <param name="merge">Short walls dropped into their longer neighbours (<see cref="WallStubMerge"/>).</param>
    public static List<PlanWallAxes.Axis> CollectThickWallAxes(View view, double cutZ, WallStubMerge.Plan merge)
    {
        var walls = new List<PlanWallAxes.Axis>();

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            if (element is not Wall wall
                || wall.Location is not LocationCurve { Curve: Line location }
                || BoundaryWeightResolver.IsThinWall(wall)
                || merge.AxisFor(wall.Id, location) is not Line axis)
            {
                continue;
            }

            double halfWidth = BoundaryWeightResolver.IsCurtain(wall) ? 0 : wall.Width / 2.0;
            bool isAuxiliary = BoundaryWeightResolver.IsAuxiliaryWall(wall);
            if (TryCreate(axis, halfWidth, cutZ, ElementIdHelper.GetRaw(wall.Id), out PlanWallAxes.Axis target, isAuxiliary))
            {
                walls.Add(target);
            }
        }

        return walls;
    }

    /// <summary>The axis the run uses for a wall: null for a dropped wall, the merged axis for a kept one, else <paramref name="original"/>.</summary>
    /// <remarks>A merged axis is a new Line nobody disposes: a view has few kept walls, and a host snapshot keeps it.</remarks>
    internal static Curve? AxisFor(this WallStubMerge.Plan merge, ElementId id, Curve? original)
        => merge.IsRemoved(id) ? null
            : merge.TryGetKeeper(id, out WallStubMerge.Keeper keeper) ? Line.CreateBound(keeper.Start, keeper.End)
            : original;

    /// <summary>Visible basic walls 30..150 mm thick, for <see cref="WallStubMerge"/>; the plan is shared by the outlines and the gap walls.</summary>
    internal static WallStubMerge.Plan CollectWallStubMerge(View view, double cutZ)
    {
        double maxWidth = UnitManager.MmToFoot(DimensionThresholds.WallStubMaxWidthMm);
        double maxLength = UnitManager.MmToFoot(DimensionThresholds.WallStubMaxLengthMm);
        var segments = new List<WallStubMerge.Segment>();
        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            if (element is not Wall { Location: LocationCurve { Curve: Line axis } } wall
                || wall.WallType?.Kind != WallKind.Basic
                || BoundaryWeightResolver.IsThinWall(wall)
                || wall.Width > maxWidth
                || wall.get_BoundingBox(view) is not BoundingBoxXYZ box
                || cutZ < box.Min.Z
                || cutZ > box.Max.Z)
            {
                continue;
            }

            // Only a wall short enough to be dropped needs its openings; a longer one only grows.
            bool hasOpenings = axis.Length <= maxLength
                && wall.FindInserts(addRectOpenings: true, includeShadows: false, includeEmbeddedWalls: true, includeSharedEmbeddedInserts: true).Count > 0;
            segments.Add(new WallStubMerge.Segment(
                ElementIdHelper.GetRaw(wall.Id),
                wall.Width,
                axis.GetEndPoint(0),
                axis.GetEndPoint(1),
                hasOpenings));
        }

        return WallStubMerge.Find(segments, maxLength, UnitManager.MmToFoot(DimensionThresholds.WallStubJoinToleranceMm));
    }

    // shortcut: faces of the world-aligned view box, so a rotated column counts by its bounding square; use real faces if rotated columns matter.
    private static List<PlanWallAxes.Axis> CollectColumnEdges(View view, double cutZ)
    {
        var edges = new List<PlanWallAxes.Axis>();
        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns]))
        {
            if (element.get_BoundingBox(view) is not BoundingBoxXYZ box)
            {
                continue;
            }

            double dx = box.Max.X - box.Min.X;
            double dy = box.Max.Y - box.Min.Y;
            if (dx <= 0 || dy <= 0)
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(element.Id);
            edges.Add(new(new XYZ(box.Min.X, box.Min.Y, cutZ), XYZ.BasisX, dx, 0, id));
            edges.Add(new(new XYZ(box.Min.X, box.Max.Y, cutZ), XYZ.BasisX, dx, 0, id));
            edges.Add(new(new XYZ(box.Min.X, box.Min.Y, cutZ), XYZ.BasisY, dy, 0, id));
            edges.Add(new(new XYZ(box.Max.X, box.Min.Y, cutZ), XYZ.BasisY, dy, 0, id));
        }

        return edges;
    }

    // shortcut: the centre and half-extents of the world-aligned view box, so a rotated column counts by its bounding square.
    public static List<ColumnCenter> CollectColumnCenters(View view, double cutZ)
    {
        var centers = new List<ColumnCenter>();
        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns]))
        {
            if (element.get_BoundingBox(view) is BoundingBoxXYZ box)
            {
                centers.Add(new(
                    ElementIdHelper.GetRaw(element.Id),
                    new XYZ((box.Min.X + box.Max.X) / 2, (box.Min.Y + box.Max.Y) / 2, cutZ),
                    Math.Max(0, (box.Max.X - box.Min.X) / 2),
                    Math.Max(0, (box.Max.Y - box.Min.Y) / 2)));
            }
        }

        return centers;
    }

    /// <param name="merge">Short walls dropped into their longer neighbours: a dropped wall is skipped, its keeper gets the merged axis.</param>
    private static List<PlanWallAxes.Axis> CollectWallAxes(View view, double cutZ, bool collectClearance, WallStubMerge.Plan merge, out List<PlanWallAxes.Axis> clearance)
    {
        var axes = new List<PlanWallAxes.Axis>();
        clearance = [];
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            if (element is not Wall wall
                || wall.Location is not LocationCurve { Curve: Curve location }
                || merge.AxisFor(wall.Id, location) is not Curve curve)
            {
                continue;
            }

            bool includeAxis = !BoundaryWeightResolver.IsCurtain(wall) && !BoundaryWeightResolver.IsThinWall(wall);
            BoundingBoxXYZ? box = collectClearance ? wall.get_BoundingBox(view) : null;
            bool includeClearance = box is not null && cutZ >= box.Min.Z && cutZ <= box.Max.Z;
            if (!includeAxis && !includeClearance)
            {
                continue;
            }
            double halfWidth = includeAxis ? wall.Width / 2.0 : 0;
            bool isAuxiliary = includeAxis && BoundaryWeightResolver.IsAuxiliaryWall(wall);

            foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(curve, minSegmentLength: 0))
            {
                if (PlanarMath.DistanceXy(start, end) <= shortCurveTolerance)
                {
                    continue;
                }

                using var segment = Line.CreateBound(new XYZ(start.X, start.Y, cutZ), new XYZ(end.X, end.Y, cutZ));
                if (includeAxis && TryCreate(
                    segment, halfWidth, cutZ, ElementIdHelper.GetRaw(wall.Id), out PlanWallAxes.Axis target, isAuxiliary))
                {
                    axes.Add(target);
                }
                if (includeClearance && TryCreate(
                    segment, 0, cutZ, ElementIdHelper.GetRaw(wall.Id), out PlanWallAxes.Axis obstacle))
                {
                    clearance.Add(obstacle);
                }
            }
        }

        return axes;
    }

    internal static bool TryCreate(Line axis, double halfWidth, double cutZ, long hostId, out PlanWallAxes.Axis target, bool isAuxiliary = false)
    {
        XYZ start = axis.GetEndPoint(0);
        XYZ end = axis.GetEndPoint(1);
        XYZ planarDelta = new(end.X - start.X, end.Y - start.Y, 0);
        if (planarDelta.IsZeroLength())
        {
            target = default;
            return false;
        }

        target = new PlanWallAxes.Axis(
            new XYZ(start.X, start.Y, cutZ), planarDelta.Normalize(), planarDelta.GetLength(), halfWidth, hostId)
        {
            IsAuxiliary = isAuxiliary,
        };
        return true;
    }
}
