using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Сопряжение углов: попарные пересечения у торцов + жадный tip↔tip bridge для незакрытых hang.
/// </summary>
internal static class WallContourCornerConjugator
{
    private const double ParallelEpsilon = 1e-9;

    /// <summary>
    /// Для каждого конца участка ищет ближайшее пересечение с любой непараллельной осью
    /// (не только с соседом в жадной цепочке — после merge коллинеарных это критично).
    /// </summary>
    public static CornerParams ConjugateAllPairs(
        IReadOnlyList<OrientedSegment> segments,
        double maxExtension,
        double minTurnSin)
    {
        int count = segments.Count;
        double?[] startParam = new double?[count];
        double?[] endParam = new double?[count];
        double[] startDistance = new double[count];
        double[] endDistance = new double[count];

        for (int index = 0; index < count; index++)
        {
            startDistance[index] = double.MaxValue;
            endDistance[index] = double.MaxValue;
        }

        for (int leftIndex = 0; leftIndex < count; leftIndex++)
        {
            OrientedSegment left = segments[leftIndex];

            for (int rightIndex = leftIndex + 1; rightIndex < count; rightIndex++)
            {
                OrientedSegment right = segments[rightIndex];

                if (Math.Abs(PlanarMath.CrossZ(left.Direction, right.Direction)) < minTurnSin)
                {
                    continue;
                }

                XYZ? hit = PlanarMath.LineIntersection(
                    left.Start,
                    left.Vector,
                    right.Start,
                    right.Vector,
                    ParallelEpsilon);

                if (hit is null)
                {
                    continue;
                }

                double onLeft = (hit - left.Start).DotProduct(left.Direction);
                double onRight = (hit - right.Start).DotProduct(right.Direction);

                if (!PlanarMath.IsWithinSegmentBand(onLeft, left.Length, maxExtension)
                    || !PlanarMath.IsWithinSegmentBand(onRight, right.Length, maxExtension))
                {
                    continue;
                }

                // Торец = в пределах maxExtension от tip; mid длинной стены (L>2×ray) по-прежнему не угол.
                if (!PlanarMath.IsNearEndpoint(onLeft, left.Length, maxExtension)
                    || !PlanarMath.IsNearEndpoint(onRight, right.Length, maxExtension))
                {
                    continue;
                }

                TryAssignEndpoint(leftIndex, onLeft, left.Length, startParam, endParam, startDistance, endDistance);
                TryAssignEndpoint(rightIndex, onRight, right.Length, startParam, endParam, startDistance, endDistance);
            }
        }

        bool closeRing = count >= 3 && AllEndpointsClosed(segments, startParam, endParam);
        return new CornerParams(startParam, endParam, closeRing);
    }

    /// <summary>
    /// Жадный tip↔tip bridge для пар висящих tip в пределах maxExtension, где line-intersection не закрыл угол.
    /// Пара допустима только если оба tip ещё без угла (null startParam/endParam).
    /// coincidentTip — зазор, при котором торцы считаются совпавшими. Такая пара мостится и при повороте
    /// меньше minTurnSin: пологий излом (касательная сторона дуги ↔ примыкающая стена) — вершина контура,
    /// а не разрыв фасада. Merge её не берёт (оси не коллинеарны), conjugacy — тоже (почти параллельны).
    /// </summary>
    public static CornerParams BridgeHangTips(
        IReadOnlyList<OrientedSegment> segments,
        CornerParams corners,
        double maxExtension,
        double minTurnSin,
        double coincidentTip)
    {
        int count = segments.Count;
        double?[] startParam = (double?[])corners.StartParam.Clone();
        double?[] endParam = (double?[])corners.EndParam.Clone();

        var tips = new List<(int SegIndex, bool IsStart, XYZ Tip)>();

        for (int index = 0; index < count; index++)
        {
            tips.Add((index, true, segments[index].Start));
            tips.Add((index, false, segments[index].End));
        }

        var candidates = new List<(int TipA, int TipB, double Distance)>();

        for (int tipA = 0; tipA < tips.Count; tipA++)
        {
            (int segA, bool isStartA, XYZ pointA) = tips[tipA];

            for (int tipB = tipA + 1; tipB < tips.Count; tipB++)
            {
                (int segB, bool isStartB, XYZ pointB) = tips[tipB];

                if (segA == segB)
                {
                    continue;
                }

                if (!IsBridgeAssignable(segments, isStartA, segA, startParam, endParam, maxExtension, minTurnSin)
                    || !IsBridgeAssignable(segments, isStartB, segB, startParam, endParam, maxExtension, minTurnSin))
                {
                    continue;
                }

                OrientedSegment left = segments[segA];
                OrientedSegment right = segments[segB];
                double distance = (pointA - pointB).GetLength();

                if (distance > maxExtension)
                {
                    continue;
                }

                // Почти параллельные оси мостятся только по совпавшим торцам: разрыв фасада между
                // ними — не угол, а вершина пологого излома существует только там, где торцы сошлись.
                if (Math.Abs(PlanarMath.CrossZ(left.Direction, right.Direction)) < minTurnSin && distance > coincidentTip)
                {
                    continue;
                }

                candidates.Add((tipA, tipB, distance));
            }
        }

        candidates.Sort((left, right) => left.Distance.CompareTo(right.Distance));

        var matched = new HashSet<int>();

        foreach ((int tipA, int tipB, _) in candidates)
        {
            if (matched.Contains(tipA) || matched.Contains(tipB))
            {
                continue;
            }

            _ = matched.Add(tipA);
            _ = matched.Add(tipB);

            (int segA, bool isStartA, XYZ pointA) = tips[tipA];
            (int segB, bool isStartB, XYZ pointB) = tips[tipB];
            XYZ midpoint = (pointA + pointB) * 0.5;

            AssignBridgeParam(segments[segA], segA, isStartA, midpoint, startParam, endParam);
            AssignBridgeParam(segments[segB], segB, isStartB, midpoint, startParam, endParam);
        }

        bool closeRing = count >= 3 && AllEndpointsClosed(segments, startParam, endParam);
        return new CornerParams(startParam, endParam, closeRing);
    }

    public static (OrientedSegment? Nearest, double Distance) FindNearestNonParallel(
        XYZ point,
        OrientedSegment self,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double minTurnSin)
    {
        OrientedSegment? nearest = null;
        double nearestDistance = double.PositiveInfinity;

        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (Math.Abs(PlanarMath.CrossZ(self.Direction, other.Direction)) < minTurnSin)
            {
                continue;
            }

            double distance = PlanarMath.DistanceToLine(point, other.Start, other.Direction);

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = other;
            }
        }

        return (nearest, nearestDistance);
    }

    private static bool IsBridgeAssignable(
        IReadOnlyList<OrientedSegment> segments,
        bool isStart,
        int index,
        double?[] startParam,
        double?[] endParam,
        double maxExtension,
        double minTurnSin)
    {
        if (isStart ? startParam[index] is not null : endParam[index] is not null)
        {
            return false;
        }

        OrientedSegment segment = segments[index];
        XYZ tip = isStart ? segment.Start : segment.End;
        (OrientedSegment? nearest, _) = FindNearestNonParallel(tip, segment, segments, index, minTurnSin);

        return nearest is null || !DiagnoseConjugacyReject(segment, nearest, maxExtension, hangingIsStart: isStart);
    }

    private static void AssignBridgeParam(
        OrientedSegment segment,
        int index,
        bool isStart,
        XYZ midpoint,
        double?[] startParam,
        double?[] endParam)
    {
        double param = (midpoint - segment.Start).DotProduct(segment.Direction);

        if (isStart)
        {
            if (startParam[index] is null)
            {
                startParam[index] = param;
            }

            return;
        }

        if (endParam[index] is null)
        {
            endParam[index] = param;
        }
    }

    /// <summary>Присваивает пересечение ближайшему концу участка (start или end), не обоим сразу.</summary>
    private static void TryAssignEndpoint(
        int index,
        double parameter,
        double length,
        double?[] startParam,
        double?[] endParam,
        double[] startDistance,
        double[] endDistance)
    {
        double toStart = Math.Abs(parameter);
        double toEnd = Math.Abs(parameter - length);

        if (toStart <= toEnd)
        {
            if (toStart < startDistance[index])
            {
                startDistance[index] = toStart;
                startParam[index] = parameter;
            }

            return;
        }

        if (toEnd < endDistance[index])
        {
            endDistance[index] = toEnd;
            endParam[index] = parameter;
        }
    }

    private static bool AllEndpointsClosed(
        IReadOnlyList<OrientedSegment> segments,
        double?[] startParam,
        double?[] endParam)
    {
        for (int index = 0; index < segments.Count; index++)
        {
            if (startParam[index] is null || endParam[index] is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Валиден ли угол пары self×other (band / торец / нет hit) — те же проверки, что ConjugateAllPairs.
    /// true — пересечение существует и находится у торцов обеих осей, но параметр не назначен
    /// (перебит ближайшим другим углом).
    /// </summary>
    private static bool DiagnoseConjugacyReject(
        OrientedSegment self,
        OrientedSegment other,
        double maxExtension,
        bool hangingIsStart)
    {
        XYZ? hit = PlanarMath.LineIntersection(
            self.Start,
            self.Vector,
            other.Start,
            other.Vector,
            ParallelEpsilon);

        if (hit is null)
        {
            return false;
        }

        double onSelf = (hit - self.Start).DotProduct(self.Direction);
        double onOther = (hit - other.Start).DotProduct(other.Direction);

        if (!PlanarMath.IsWithinSegmentBand(onSelf, self.Length, maxExtension)
            || !PlanarMath.IsWithinSegmentBand(onOther, other.Length, maxExtension)
            || !PlanarMath.IsNearEndpoint(onSelf, self.Length, maxExtension)
            || !PlanarMath.IsNearEndpoint(onOther, other.Length, maxExtension))
        {
            return false;
        }

        double toStart = Math.Abs(onSelf);
        double toEnd = Math.Abs(onSelf - self.Length);
        bool hitNearHangingTip = hangingIsStart ? toStart <= toEnd : toEnd <= toStart;

        return hitNearHangingTip;
    }
}
