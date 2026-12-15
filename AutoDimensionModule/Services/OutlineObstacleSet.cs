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
    private readonly Dictionary<LabelPoint, Dictionary<long, LabelQuad[]>> _byHost = [];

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

    /// <summary>
    /// Plan outlines of one element for a dimension along <paramref name="direction"/>: the solid spans and the centrelines across openings
    /// of a wall, the footprint of a column. Empty for a host without an outline.
    /// </summary>
    internal IReadOnlyList<LabelQuad> OutlinesOf(XYZ direction, long hostId)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(direction);
        var key = new LabelPoint(axis.X, axis.Y);
        if (!_byHost.TryGetValue(key, out Dictionary<long, LabelQuad[]>? byHost))
        {
            byHost = Outlines(axis)
                .GroupBy(static outline => outline.HostId)
                .ToDictionary(static group => group.Key, static group => group.Select(static outline => outline.Frame).ToArray());
            _byHost.Add(key, byHost);
        }

        return byHost.TryGetValue(hostId, out LabelQuad[]? frames) ? frames : [];
    }

    public IEnumerator<PlanWallAxes.Axis> GetEnumerator() => axes.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
