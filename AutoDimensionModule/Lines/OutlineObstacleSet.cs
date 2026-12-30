using System.Collections;
using Autodesk.Revit.DB;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using GeometryUtils;

namespace AutoDimensionModule.Lines;

/// <summary>
/// The obstacle set behind Gap, Proportion, Crowding and the depth scores.
/// Axes are the wall-axis obstacles every consumer may iterate; a set with outlines measures depth
/// from <see cref="IGapObstacles.Outlines"/> instead of from the axes (<see cref="IGapObstacles.DepthFromOutlines"/>).
/// </summary>
internal interface IGapObstacles : IReadOnlyList<PlanWallAxes.Axis>
{
    /// <summary>Visible wall and column outlines per canonical plan axis direction, cached per direction; empty for a plain axis set.</summary>
    public IReadOnlyList<(long HostId, LabelQuad Frame)> Outlines(XYZ direction, bool crowding = false);

    /// <summary>True when depth is measured from <see cref="Outlines"/> and the axes are not appended as depth segments.</summary>
    public bool DepthFromOutlines { get; }
}

/// <summary>Plain wall-axis obstacles: depth comes from the axes themselves.</summary>
internal sealed class AxisObstacleList(IReadOnlyList<PlanWallAxes.Axis> axes) : IGapObstacles
{
    public int Count => axes.Count;

    public PlanWallAxes.Axis this[int index] => axes[index];

    public IReadOnlyList<(long HostId, LabelQuad Frame)> Outlines(XYZ direction, bool crowding = false) => [];

    public bool DepthFromOutlines => false;

    public IEnumerator<PlanWallAxes.Axis> GetEnumerator() => axes.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Gap obstacles that also carry the visible wall and column outlines and wall centreline segments across openings.
/// Plain lists (<see cref="AxisObstacleList"/>) keep the wall-axis obstacles for depth.
/// </summary>
internal sealed class OutlineObstacleSet(
    IReadOnlyList<PlanWallAxes.Axis> axes,
    Func<XYZ, IReadOnlyList<(long HostId, LabelQuad Frame)>> collect,
    Func<XYZ, IReadOnlyList<(long HostId, LabelQuad Frame)>>? collectCrowding = null) : IGapObstacles
{
    private readonly Dictionary<(LabelPoint Direction, bool Crowding), IReadOnlyList<(long HostId, LabelQuad Frame)>> _byDirection = [];

    public int Count => axes.Count;

    public PlanWallAxes.Axis this[int index] => axes[index];

    public bool DepthFromOutlines => true;

    /// <summary>Depth obstacles for a dimension along <paramref name="direction"/>, cached per plan axis.</summary>
    public IReadOnlyList<(long HostId, LabelQuad Frame)> Outlines(XYZ direction, bool crowding = false)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(direction);
        crowding &= collectCrowding is not null;
        var key = (new LabelPoint(axis.X, axis.Y), crowding);
        if (!_byDirection.TryGetValue(key, out IReadOnlyList<(long HostId, LabelQuad Frame)>? frames))
        {
            frames = (crowding ? collectCrowding! : collect)(axis);
            _byDirection.Add(key, frames);
        }

        return frames;
    }

    public IEnumerator<PlanWallAxes.Axis> GetEnumerator() => axes.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
