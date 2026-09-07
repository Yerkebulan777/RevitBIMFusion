using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Строит стороны периметрального контура из осевых участков стен.
/// Пайплайн: ориентация → SpurFilter → CornerConjugator → EdgeBuilder → SpurFilter (hang→spur).
/// </summary>
public static class WallContourRayCloser
{
    /// <summary>
    /// Собрать валидные стороны контура (оба угла найдены). Висящие участки в WallContourBuildResult.Edges не входят.
    /// segments — слитые коллинеарные осевые участки; maxExtension — допуск удлинения/обрезки до точки
    /// пересечения; naturalGap — продление ≤ порога считается natural в статистике; tolerance — допуск
    /// нулевой длины; minTurnSin — мин. |sin| угла между соседями, |sin| ≥ порога → поворот в [30°, 150°]
    /// при 0.5; maxParallelStubSin — max |sin| для отсечения короткого параллельного stub (тесселяция дуги);
    /// maxParallelStubPerp — max |Δperp| до более длинной почти параллельной оси.
    /// </summary>
    public static WallContourBuildResult Close(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double naturalGap,
        double tolerance,
        double minTurnSin,
        double maxParallelStubSin,
        double maxParallelStubPerp)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count < 3)
        {
            return Failure("меньше трёх стеновых участков");
        }

        List<OrientedSegment> oriented = OrientSegments(segments, tolerance);

        if (oriented.Count < 3)
        {
            return Failure("меньше трёх ненулевых стеновых участков");
        }

        (List<OrientedSegment> withoutSpurs, List<WallContourDroppedInfo> spurDropped) =
            WallContourSpurFilter.DropInteriorSpurs(oriented, naturalGap, maxExtension, minTurnSin);

        if (withoutSpurs.Count < 3)
        {
            return Failure(
                "меньше трёх стеновых участков после отсева interior spur",
                dropped: spurDropped);
        }

        CornerParams corners = WallContourCornerConjugator.ConjugateAllPairs(withoutSpurs, maxExtension, minTurnSin);
        corners = WallContourCornerConjugator.BridgeHangTips(
            withoutSpurs, corners, maxExtension, minTurnSin, naturalGap);
        EdgeBuildResult built = WallContourEdgeBuilder.BuildEdges(
            withoutSpurs,
            corners,
            naturalGap,
            tolerance,
            minTurnSin,
            maxParallelStubSin,
            maxParallelStubPerp);

        (List<WallContourHangInfo> hangs, List<WallContourDroppedInfo> hangSpurs) =
            WallContourSpurFilter.ReclassifyInteriorHangSpurs(
                built.Hangs, withoutSpurs, naturalGap, maxExtension, minTurnSin);

        List<WallContourDroppedInfo> allDropped = [.. spurDropped, .. built.Dropped, .. hangSpurs];

        if (built.Edges.Count == 0)
        {
            return Failure("после сопряжения не построено ни одной валидной стороны", hangs, allDropped);
        }

        bool closedRing = corners.CloseRing
            && hangs.Count == 0
            && built.Edges.Count == withoutSpurs.Count;

        if (closedRing)
        {
            return new WallContourBuildResult(built.Edges, FailureReason: null, [], allDropped);
        }

        string reason = built.Edges.Count < 3
            ? "замкнутый контур не собран — возвращаются только валидные стороны"
            : "контур не замкнулся — возвращаются только валидные стороны";
        return new WallContourBuildResult(built.Edges, reason, hangs, allDropped);
    }

    private static List<OrientedSegment> OrientSegments(IReadOnlyList<WallContourSourceSegment> segments, double tolerance)
    {
        var oriented = new List<OrientedSegment>(segments.Count);

        foreach (WallContourSourceSegment source in segments)
        {
            XYZ delta = source.End - source.Start;
            double length = delta.GetLength();

            if (length <= tolerance)
            {
                continue;
            }

            oriented.Add(new OrientedSegment(source, source.Start, source.End, delta / length, length));
        }

        return oriented;
    }

    private static WallContourBuildResult Failure(
        string reason,
        IReadOnlyList<WallContourHangInfo>? hangs = null,
        IReadOnlyList<WallContourDroppedInfo>? dropped = null) =>
        new([], reason, hangs ?? [], dropped ?? []);
}
