using System.Collections;
using AutoDimensionModule.Services.TextLayout;
using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>
/// Gap obstacles that also carry the visible wall and column outlines and wall centreline segments across openings.
/// Crowding takes its depth-rectangle obstacles from <see cref="Outlines"/> when the list it receives is one of these; plain lists keep the wall-axis obstacles.
/// </summary>
internal sealed class OutlineObstacleSet(
    IReadOnlyList<PlanWallAxes.Axis> axes,
    Func<XYZ, IReadOnlyList<(long HostId, LabelQuad Frame)>> collect,
    Func<XYZ, IReadOnlyList<(long HostId, LabelQuad Frame)>>? collectCrowding = null) : IReadOnlyList<PlanWallAxes.Axis>
{
    private readonly Dictionary<(LabelPoint Direction, bool Crowding), IReadOnlyList<(long HostId, LabelQuad Frame)>> _byDirection = [];

    public int Count => axes.Count;

    public PlanWallAxes.Axis this[int index] => axes[index];

    /// <summary>Depth obstacles for a dimension along <paramref name="direction"/>, cached per plan axis.</summary>
    internal IReadOnlyList<(long HostId, LabelQuad Frame)> Outlines(XYZ direction, bool crowding = false)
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
