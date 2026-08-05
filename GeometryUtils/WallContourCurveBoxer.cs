namespace GeometryUtils;

/// <summary>
/// Заменяет тесселяцию дуговой стены прямыми участками, описанными вокруг дуги.
/// <para>
/// Пайплайн <see cref="WallContourRayCloser"/> построен на прямых осях и углах: соседние хорды
/// тесселяции почти параллельны, поэтому не проходят <c>minTurnSin</c> как партнёры по углу и не
/// дают ни одной стороны контура — дуга выпадает из кольца.
/// </para>
/// <para>
/// Форма замены — по углу поворота дуги. Дуга в углу здания (поворот ≥ <c>minTurnSin</c>):
/// касательные на концах продлеваются до пересечения — острый угол из двух сторон, коллинеарных
/// примыкающим стенам. Пологая дуга-эркер: описанный полупрямоугольник — стойка по глубине
/// выступа, полка по хорде, стойка обратно.
/// </para>
/// </summary>
public static class WallContourCurveBoxer
{
    /// <summary>
    /// Каждый источник из нескольких связанных участков → прямые стороны описанной фигуры.
    /// Прямые источники и одиночные участки возвращаются как есть.
    /// </summary>
    /// <param name="segments">Сырые осевые участки (порядок тесселяции внутри источника сохранён).</param>
    /// <param name="maxBulge">
    /// Глубина выступа, ниже которой пологая дуга схлопывается в одну хорду — стойки короче
    /// порога не несут смысла и упираются в short curve tolerance.
    /// </param>
    /// <param name="minTurnSin">
    /// Мин. |sin| угла между касательными на концах для угловой дуги; ниже — дуга считается пологой.
    /// </param>
    /// <param name="tolerance">Допуск нулевой длины и разрыва цепочки.</param>
    public static IReadOnlyList<WallContourSourceSegment> BoxCurvedRuns(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxBulge,
        double minTurnSin,
        double tolerance)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return segments;
        }

        var bySource = new Dictionary<long, List<WallContourSourceSegment>>();
        var order = new List<long>();

        foreach (WallContourSourceSegment segment in segments)
        {
            if (!bySource.TryGetValue(segment.SourceId, out List<WallContourSourceSegment>? run))
            {
                run = [];
                bySource[segment.SourceId] = run;
                order.Add(segment.SourceId);
            }

            run.Add(segment);
        }

        var result = new List<WallContourSourceSegment>(segments.Count);

        foreach (long sourceId in order)
        {
            List<WallContourSourceSegment> run = bySource[sourceId];

            if (run.Count < 2 || !IsConnectedChain(run, tolerance))
            {
                result.AddRange(run);
                continue;
            }

            result.AddRange(BoxRun(run, maxBulge, minTurnSin, tolerance));
        }

        return result;
    }

    /// <summary>Участки идут подряд по тесселяции: конец предыдущего совпадает с началом следующего.</summary>
    private static bool IsConnectedChain(List<WallContourSourceSegment> run, double tolerance)
    {
        for (int index = 1; index < run.Count; index++)
        {
            if (run[index - 1].End.DistanceTo(run[index].Start) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static List<WallContourSourceSegment> BoxRun(
        List<WallContourSourceSegment> run,
        double maxBulge,
        double minTurnSin,
        double tolerance)
    {
        long sourceId = run[0].SourceId;
        TopologyPoint chordStart = run[0].Start;
        TopologyPoint chordEnd = run[^1].End;
        TopologyPoint chord = chordEnd - chordStart;
        double chordLength = chord.Length;

        if (chordLength <= tolerance)
        {
            // Замкнутая на себя цепочка (полный круг) — описанной фигуры нет.
            return run;
        }

        if (!TryEndTangents(run, tolerance, out TopologyPoint startTangent, out TopologyPoint endTangent))
        {
            return run;
        }

        // Угол по касательным — только для скругления угла здания: поворот в [minTurnSin, 90°].
        // За 90° (апсида, эркер) касательные расходятся и пересекаются шипом далеко от дуги.
        bool cornerShaped = Math.Abs(startTangent.Cross(endTangent)) >= minTurnSin
            && startTangent.Dot(endTangent) >= 0;

        if (cornerShaped
            && TryTangentCorner(chordStart, startTangent, chordEnd, endTangent, tolerance, out TopologyPoint corner))
        {
            return
            [
                new WallContourSourceSegment(sourceId, chordStart, corner, startTangent),
                new WallContourSourceSegment(sourceId, corner, chordEnd, endTangent)
            ];
        }

        return BoxShallowArc(sourceId, run, chordStart, chordEnd, chord / chordLength, maxBulge);
    }

    private static bool TryDirection(WallContourSourceSegment segment, double tolerance, out TopologyPoint direction)
    {
        TopologyPoint delta = segment.End - segment.Start;
        double length = delta.Length;

        if (length <= tolerance)
        {
            direction = default;
            return false;
        }

        direction = delta / length;
        return true;
    }

    /// <summary>
    /// Касательные на концах дуги. Хорда — секущая: её направление совпадает с касательной
    /// в середине хорды, а не на торце. При равномерной тесселяции направление поворачивается на
    /// одинаковый угол за хорду, поэтому касательная на торце = крайняя хорда, довёрнутая на
    /// половину шага поворота наружу.
    /// </summary>
    private static bool TryEndTangents(
        List<WallContourSourceSegment> run,
        double tolerance,
        out TopologyPoint startTangent,
        out TopologyPoint endTangent)
    {
        startTangent = default;
        endTangent = default;

        if (!TryDirection(run[0], tolerance, out TopologyPoint first)
            || !TryDirection(run[1], tolerance, out TopologyPoint second)
            || !TryDirection(run[^1], tolerance, out TopologyPoint last)
            || !TryDirection(run[^2], tolerance, out TopologyPoint beforeLast))
        {
            return false;
        }

        startTangent = Rotate(first, -SignedTurn(first, second) * 0.5);
        endTangent = Rotate(last, SignedTurn(beforeLast, last) * 0.5);
        return true;
    }

    private static double SignedTurn(TopologyPoint from, TopologyPoint to) =>
        Math.Atan2(from.Cross(to), from.Dot(to));

    private static TopologyPoint Rotate(TopologyPoint vector, double angle)
    {
        double cos = Math.Cos(angle);
        double sin = Math.Sin(angle);
        return new TopologyPoint((vector.X * cos) - (vector.Y * sin), (vector.X * sin) + (vector.Y * cos));
    }

    /// <summary>
    /// Пересечение касательных: угол должен лежать впереди начальной касательной и позади конечной,
    /// иначе дуга «вывернута» и острый угол её не описывает.
    /// </summary>
    private static bool TryTangentCorner(
        TopologyPoint start,
        TopologyPoint startTangent,
        TopologyPoint end,
        TopologyPoint endTangent,
        double tolerance,
        out TopologyPoint corner)
    {
        corner = default;
        TopologyPoint? hit = PlanarMath.LineIntersection(start, startTangent, end, endTangent, tolerance);

        if (hit is null)
        {
            return false;
        }

        corner = hit.Value;
        return (corner - start).Dot(startTangent) > tolerance
            && (corner - end).Dot(endTangent) < -tolerance;
    }

    private static List<WallContourSourceSegment> BoxShallowArc(
        long sourceId,
        List<WallContourSourceSegment> run,
        TopologyPoint chordStart,
        TopologyPoint chordEnd,
        TopologyPoint chordDirection,
        double maxBulge)
    {
        TopologyPoint normal = new(-chordDirection.Y, chordDirection.X);
        double signedBulge = 0;

        foreach (WallContourSourceSegment segment in run)
        {
            double deviation = (segment.End - chordStart).Dot(normal);

            if (Math.Abs(deviation) > Math.Abs(signedBulge))
            {
                signedBulge = deviation;
            }
        }

        if (Math.Abs(signedBulge) <= maxBulge)
        {
            // Выступ в пределах порога — дуга и есть своя хорда.
            return [new WallContourSourceSegment(sourceId, chordStart, chordEnd, chordDirection)];
        }

        TopologyPoint offset = normal * signedBulge;
        TopologyPoint riserStart = chordStart + offset;
        TopologyPoint riserEnd = chordEnd + offset;
        TopologyPoint riserDirection = signedBulge >= 0 ? normal : normal.Negate();

        return
        [
            new WallContourSourceSegment(sourceId, chordStart, riserStart, riserDirection),
            new WallContourSourceSegment(sourceId, riserStart, riserEnd, chordDirection),
            new WallContourSourceSegment(sourceId, riserEnd, chordEnd, riserDirection.Negate())
        ];
    }
}
