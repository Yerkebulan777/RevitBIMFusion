using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>
/// Before the visible wall outlines are built: a short visible wall (30..150 mm thick, no openings, at most
/// WallStubMaxLengthMm (1500 mm) long) that continues a wall of the same thickness (± the join tolerance) end to end
/// is dropped, and the wall it continues is extended over it. Only the run's view of the walls changes, never the model.
/// </summary>
internal static class WallStubMerge
{
    internal readonly record struct Segment(long Id, double WidthFt, XYZ Start, XYZ End, bool HasOpenings);

    /// <param name="Joints">Ends of the merged walls inside the new axis: their end faces there are not references.</param>
    internal readonly record struct Keeper(XYZ Start, XYZ End, long[] Absorbed, XYZ[] Joints);

    internal sealed class Plan(IReadOnlyDictionary<long, Keeper> keepers, IReadOnlyDictionary<long, long> removed, double toleranceFt)
    {
        internal static Plan Empty { get; } = new(new Dictionary<long, Keeper>(), new Dictionary<long, long>(), 0);

        /// <summary>The join tolerance the walls were merged with; the joint faces are matched with it too.</summary>
        internal double ToleranceFt => toleranceFt;

        /// <summary>Extended walls, by raw id: the new axis ends and the ids of the walls they took over.</summary>
        internal IReadOnlyDictionary<long, Keeper> Keepers => keepers;

        /// <summary>Dropped wall raw id → raw id of the wall that took it over.</summary>
        internal IReadOnlyDictionary<long, long> Removed => removed;

        internal bool IsRemoved(ElementId id) => removed.ContainsKey(ElementIdHelper.GetRaw(id));

        internal bool TryGetKeeper(ElementId id, out Keeper keeper) => keepers.TryGetValue(ElementIdHelper.GetRaw(id), out keeper);

        /// <summary>The id the run counts a wall under: the kept wall for a dropped one, else the id itself.</summary>
        internal long KeeperOf(long rawId) => removed.TryGetValue(rawId, out long keeper) ? keeper : rawId;

        /// <summary>The real walls behind a counted id: the kept wall and the walls it took over.</summary>
        internal IReadOnlyList<long> Members(long rawId)
            => keepers.TryGetValue(rawId, out Keeper keeper) ? [rawId, .. keeper.Absorbed] : [rawId];
    }

    /// <summary>An end face (normal along the merged axis) at one of its joints.</summary>
    internal static bool IsJointFace(XYZ faceNormal, XYZ faceCenter, Keeper keeper, double toleranceFt)
    {
        XYZ direction = (PlanarMath.Flatten(keeper.End) - PlanarMath.Flatten(keeper.Start)).Normalize();
        return Math.Abs(faceNormal.DotProduct(direction)) > 0.999
            && keeper.Joints.Any(joint => Math.Abs((PlanarMath.Flatten(faceCenter) - PlanarMath.Flatten(joint)).DotProduct(direction)) <= toleranceFt);
    }

    // shortcut: every pair of candidate walls is tried, O(n²) per pass; bucket by axis line if a view has thousands of 30..150 mm walls.
    internal static Plan Find(IReadOnlyList<Segment> walls, double maxLengthFt, double toleranceFt)
    {
        var original = walls.ToDictionary(static wall => wall.Id);
        var live = walls.ToDictionary(static wall => wall.Id, static wall => (Wall: wall, Absorbed: new List<long>()));
        var removed = new Dictionary<long, long>();
        bool changed = true;
        while (changed)
        {
            changed = false;
            // Longest first, so a stub joins the long wall it touches before another stub.
            long[] ids = [.. live.Keys.OrderByDescending(id => Length(live[id].Wall)).ThenBy(static id => id)];
            for (int i = 0; i < ids.Length; i++)
            {
                for (int j = i + 1; j < ids.Length; j++)
                {
                    if (!live.ContainsKey(ids[i]) || !live.ContainsKey(ids[j]))
                    {
                        continue;
                    }

                    Segment a = live[ids[i]].Wall;
                    Segment b = live[ids[j]].Wall;
                    if (Math.Abs(a.WidthFt - b.WidthFt) > toleranceFt)
                    {
                        continue;
                    }

                    // The shorter wall goes; of two equal ones, the one without openings, else the later id.
                    double lengthA = Length(a);
                    double lengthB = Length(b);
                    bool dropB = lengthA > lengthB + 1e-9 || (lengthA >= lengthB - 1e-9 && (!b.HasOpenings || a.HasOpenings));
                    (Segment keep, Segment drop) = dropB ? (a, b) : (b, a);
                    if (drop.HasOpenings || Length(drop) > maxLengthFt + 1e-9 || !TryJoin(keep, drop, toleranceFt, out Segment joined))
                    {
                        continue;
                    }

                    List<long> absorbed = live[keep.Id].Absorbed;
                    absorbed.Add(drop.Id);
                    absorbed.AddRange(live[drop.Id].Absorbed);
                    foreach (long id in live[drop.Id].Absorbed)
                    {
                        removed[id] = keep.Id;
                    }

                    removed[drop.Id] = keep.Id;

                    live[keep.Id] = (joined, absorbed);
                    _ = live.Remove(drop.Id);
                    changed = true;
                }
            }
        }

        var keepers = live.Values
            .Where(static item => item.Absorbed.Count > 0)
            .ToDictionary(static item => item.Wall.Id, item => new Keeper(
                item.Wall.Start,
                item.Wall.End,
                [.. item.Absorbed],
                FindJoints(item.Wall, item.Absorbed.Concat([item.Wall.Id]).Select(id => original[id]), toleranceFt)));
        return new Plan(keepers, removed, toleranceFt);
    }

    private static XYZ[] FindJoints(Segment joined, IEnumerable<Segment> members, double toleranceFt)
    {
        XYZ start = PlanarMath.Flatten(joined.Start);
        XYZ direction = (PlanarMath.Flatten(joined.End) - start).Normalize();
        double length = Length(joined);
        return [.. members
            .SelectMany(static wall => new[] { wall.Start, wall.End })
            .Where(point =>
            {
                double along = (PlanarMath.Flatten(point) - start).DotProduct(direction);
                return along > toleranceFt && along < length - toleranceFt;
            })];
    }

    // Collinear in plan (both ends of the dropped wall on the kept axis) and end to end (neither a gap nor an overlap beyond the tolerance).
    private static bool TryJoin(Segment keep, Segment drop, double toleranceFt, out Segment joined)
    {
        joined = keep;
        XYZ start = PlanarMath.Flatten(keep.Start);
        XYZ direction = (PlanarMath.Flatten(keep.End) - start).Normalize();
        XYZ normal = new(-direction.Y, direction.X, 0);
        XYZ dropStart = PlanarMath.Flatten(drop.Start) - start;
        XYZ dropEnd = PlanarMath.Flatten(drop.End) - start;
        if (Math.Abs(dropStart.DotProduct(normal)) > toleranceFt || Math.Abs(dropEnd.DotProduct(normal)) > toleranceFt)
        {
            return false;
        }

        double keepLength = Length(keep);
        double from = Math.Min(dropStart.DotProduct(direction), dropEnd.DotProduct(direction));
        double to = Math.Max(dropStart.DotProduct(direction), dropEnd.DotProduct(direction));
        double gap = Math.Max(from - keepLength, -to);
        if (Math.Abs(gap) > toleranceFt)
        {
            return false;
        }

        XYZ along = new(direction.X, direction.Y, 0);
        joined = keep with
        {
            Start = keep.Start + (along * Math.Min(0, from)),
            End = keep.Start + (along * Math.Max(keepLength, to)),
        };
        return true;
    }

    private static double Length(Segment wall) => PlanarMath.Flatten(wall.End).DistanceTo(PlanarMath.Flatten(wall.Start));
}
