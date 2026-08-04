namespace GeometryUtils;

/// <summary>Замыкает периметральные стеновые участки продлением осей до пересечения с непараллельными соседями.</summary>
public static class WallContourRayCloser
{
    private const double ParallelEpsilon = 1e-9;

    /// <summary>
    /// Построить стороны контура продлением концов сегментов до пересечения с непараллельными соседями.
    /// Возвращает только участки с обоими найденными углами; висящие не включаются.
    /// При полном замыкании стороны упорядочиваются в кольцо; иначе — как есть, с <see cref="WallContourBuildResult.FailureReason"/>.
    /// </summary>
    /// <param name="segments">Стеновые участки (предварительно слитые коллинеарные).</param>
    /// <param name="maxExtension">Максимальное продление конца сегмента до точки пересечения (в единицах координат).</param>
    /// <param name="naturalGap">Продление в пределах этого порога классифицируется как natural-соединение.</param>
    /// <param name="tolerance">Допуск совпадения угловых точек при упорядочивании полигона.</param>
    public static WallContourBuildResult Close(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double naturalGap,
        double tolerance)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count < 3)
        {
            return Failure("меньше трёх стеновых участков");
        }

        var oriented = new List<OrientedSegment>(segments.Count);
        for (int index = 0; index < segments.Count; index++)
        {
            WallContourSourceSegment s = segments[index];
            TopologyPoint delta = s.End - s.Start;
            double length = delta.Length;

            if (length <= tolerance)
            {
                continue;
            }

            TopologyPoint dir = delta / length;
            oriented.Add(new OrientedSegment(s, dir, length));
        }

        if (oriented.Count < 3)
        {
            return Failure("меньше трёх ненулевых стеновых участков");
        }

        var edges = new List<WallContourEdge>(oriented.Count);
        var hangs = new List<WallContourHangInfo>();
        int natural = 0;
        int extension = 0;
        double maxExtensionLength = 0;

        foreach (OrientedSegment current in oriented)
        {
            double? leftCornerParam = null;
            double? rightCornerParam = null;
            double nearestLeft = double.PositiveInfinity;
            double nearestRight = double.PositiveInfinity;

            foreach (OrientedSegment other in oriented)
            {
                if (ReferenceEquals(current, other))
                {
                    continue;
                }

                if (Math.Abs(current.Direction.Cross(other.Direction)) <= ParallelEpsilon)
                {
                    continue;
                }

                nearestLeft = Math.Min(nearestLeft, PlanarMath.DistanceToLine(current.Start, other.Start, other.Direction));
                nearestRight = Math.Min(nearestRight, PlanarMath.DistanceToLine(current.End, other.Start, other.Direction));

                TopologyPoint? hit = PlanarMath.LineIntersection(
                    current.Start, current.Vector,
                    other.Start, other.Vector,
                    ParallelEpsilon);

                if (hit is null)
                {
                    continue;
                }

                // Параметр вдоль оси current: t=0 в Start, t=Length в End.
                double t = (hit.Value - current.Start).Dot(current.Direction);

                // Параметр вдоль оси other.
                double otherT = (hit.Value - other.Start).Dot(other.Direction);

                // Ray-from-end модель: точка принимается, если она достижима лучом из конца current
                // (t ≤ 0 — луч из Start против направления; t ≥ Length — луч из End по направлению)
                // И лучом из конца other в пределах maxExtension.
                // Угол слева — точка впереди Start (t ≤ 0); угол справа — впереди End (t ≥ Length).
                bool currentLeftRay = t <= 0 && -t <= maxExtension;
                bool currentRightRay = t >= current.Length && t - current.Length <= maxExtension;

                if (!currentLeftRay && !currentRightRay)
                {
                    continue;
                }

                bool otherReachable = (otherT <= 0 && -otherT <= maxExtension)
                    || (otherT >= other.Length && otherT - other.Length <= maxExtension);

                if (!otherReachable)
                {
                    continue;
                }

                // Ближайший угол слева (t ≤ 0): наибольший t (ближе к сегменту).
                // Ближайший угол справа (t ≥ Length): наименьший t (ближе к сегменту).
                if (currentLeftRay)
                {
                    if (leftCornerParam is null || t > leftCornerParam.Value)
                    {
                        leftCornerParam = t;
                    }
                }

                if (currentRightRay)
                {
                    if (rightCornerParam is null || t < rightCornerParam.Value)
                    {
                        rightCornerParam = t;
                    }
                }
            }

            if (leftCornerParam is null)
            {
                hangs.Add(new WallContourHangInfo(
                    current.Source.SourceId,
                    current.Start,
                    IsStartEnd: true,
                    nearestLeft));
            }

            if (rightCornerParam is null)
            {
                hangs.Add(new WallContourHangInfo(
                    current.Source.SourceId,
                    current.End,
                    IsStartEnd: false,
                    nearestRight));
            }

            if (leftCornerParam is null || rightCornerParam is null)
            {
                continue;
            }

            double leftT = leftCornerParam.Value;
            double rightT = rightCornerParam.Value;

            if (rightT - leftT <= tolerance)
            {
                continue;
            }

            TopologyPoint start = current.Start + (current.Direction * leftT);
            TopologyPoint end = current.Start + (current.Direction * rightT);

            double leftExtension = Math.Abs(leftT);
            double rightExtension = Math.Abs(rightT - current.Length);
            edges.Add(new WallContourEdge(start, end, WallContourEdgeKind.Wall, current.Source.SourceId, current.Source.WallDirection));
            Accumulate(leftExtension, naturalGap, ref natural, ref extension, ref maxExtensionLength);
            Accumulate(rightExtension, naturalGap, ref natural, ref extension, ref maxExtensionLength);
        }

        var stats = new WallContourStats(natural, extension, maxExtensionLength);

        if (edges.Count == 0)
        {
            return Failure("после продления лучей не построено ни одной валидной стороны", hangs, stats);
        }

        // Полное кольцо — упорядочиваем; иначе отдаём только валидные стороны без fallback на исходники.
        if (edges.Count >= 3)
        {
            List<WallContourEdge>? ordered = OrderPolygon(edges, Math.Max(tolerance, naturalGap));

            if (ordered is not null)
            {
                return new WallContourBuildResult(ordered, stats, null, []);
            }
        }

        string reason = edges.Count < 3
            ? "замкнутый контур не собран — возвращаются только валидные стороны"
            : "контур не замкнулся по общим углам — возвращаются только валидные стороны";
        return new WallContourBuildResult(edges, stats, reason, hangs);
    }

    private static void Accumulate(
        double extension,
        double naturalGap,
        ref int natural,
        ref int extensionCount,
        ref double maxLength)
    {
        if (extension <= naturalGap)
        {
            natural++;
        }
        else
        {
            extensionCount++;
        }

        maxLength = Math.Max(maxLength, extension);
    }

    private static List<WallContourEdge>? OrderPolygon(IReadOnlyList<WallContourEdge> edges, double snapTolerance)
    {
        // Жадно: начиная с первого ребра, ищем следующее, чей старт совпадает с концом текущего
        // (с допуском snapTolerance). Перебираем оба направления каждого неиспользованного ребра.
        int n = edges.Count;
        var used = new bool[n];
        var ordered = new List<WallContourEdge>(n);
        TopologyPoint current = edges[0].End;
        ordered.Add(edges[0]);
        used[0] = true;
        int count = 1;

        while (count < n)
        {
            bool found = false;

            for (int index = 0; index < n; index++)
            {
                if (used[index])
                {
                    continue;
                }

                WallContourEdge candidate = edges[index];

                if (candidate.Start.DistanceTo(current) <= snapTolerance)
                {
                    ordered.Add(candidate);
                    current = candidate.End;
                    used[index] = true;
                    count++;
                    found = true;
                    break;
                }

                if (candidate.End.DistanceTo(current) <= snapTolerance)
                {
                    ordered.Add(new WallContourEdge(candidate.End, candidate.Start, candidate.Kind, candidate.SourceId, candidate.WallDirection));
                    current = candidate.Start;
                    used[index] = true;
                    count++;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return null;
            }
        }

        if (ordered[^1].End.DistanceTo(ordered[0].Start) > snapTolerance)
        {
            return null;
        }

        return ordered;
    }

    private static WallContourBuildResult Failure(
        string reason,
        IReadOnlyList<WallContourHangInfo>? hangs = null,
        WallContourStats? stats = null) =>
        new([], stats ?? new WallContourStats(0, 0, 0), reason, hangs ?? []);

    private sealed record OrientedSegment(WallContourSourceSegment Source, TopologyPoint Direction, double Length)
    {
        public TopologyPoint Start => Source.Start;
        public TopologyPoint End => Source.End;
        public TopologyPoint Vector => End - Start;
    }
}
