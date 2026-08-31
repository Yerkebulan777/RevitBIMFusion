using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Заменяет тесселяцию дуговой стены прямыми участками, описанными вокруг дуги.
/// Пайплайн WallContourRayCloser построен на прямых осях и углах: соседние хорды
/// тесселяции почти параллельны, поэтому не проходят minTurnSin как партнёры по углу и не
/// дают ни одной стороны контура — дуга выпадает из кольца.
/// Форма замены — по углу поворота дуги. Дуга в углу здания (поворот ≥ minTurnSin):
/// касательные на концах продлеваются до пересечения — острый угол из двух сторон, коллинеарных
/// примыкающим стенам. Пологая дуга-эркер: описанный полупрямоугольник — стойка по глубине
/// выступа, полка по хорде, стойка обратно.
/// </summary>
public static class WallContourCurveBoxer
{
    /// <summary>
    /// Каждый источник из нескольких связанных участков → прямые стороны описанной фигуры.
    /// Прямые источники и одиночные участки возвращаются как есть.
    /// segments — сырые осевые участки (порядок тесселяции внутри источника сохранён);
    /// maxBulge — глубина выступа, ниже которой пологая дуга схлопывается в одну хорду — стойки
    /// короче порога не несут смысла и упираются в short curve tolerance; minTurnSin — мин. |sin| угла
    /// между касательными на концах для угловой дуги, ниже — дуга считается пологой;
    /// tolerance — допуск нулевой длины и разрыва цепочки.
    /// </summary>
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
        double width = run[0].Width;
        XYZ chordStart = run[0].Start;
        XYZ chordEnd = run[^1].End;
        XYZ chord = chordEnd - chordStart;
        double chordLength = chord.GetLength();

        if (chordLength <= tolerance)
        {
            // Замкнутая на себя цепочка (полный круг) — описанной фигуры нет.
            return run;
        }

        if (!TryEndTangents(run, tolerance, out XYZ startTangent, out XYZ endTangent))
        {
            return run;
        }

        // Угол по касательным — только для скругления угла здания: поворот в [minTurnSin, 90°].
        // За 90° (апсида, эркер) касательные расходятся и пересекаются шипом далеко от дуги.
        bool cornerShaped = Math.Abs(PlanarMath.CrossZ(startTangent, endTangent)) >= minTurnSin
            && startTangent.DotProduct(endTangent) >= 0;

        return cornerShaped
            && TryTangentCorner(chordStart, startTangent, chordEnd, endTangent, tolerance, out XYZ corner)
            ? [
                new WallContourSourceSegment(sourceId, chordStart, corner, startTangent, width),
                new WallContourSourceSegment(sourceId, corner, chordEnd, endTangent, width)
            ]
            : BoxShallowArc(sourceId, width, run, chordStart, chordEnd, chord / chordLength, maxBulge);
    }

    private static bool TryDirection(WallContourSourceSegment segment, double tolerance, out XYZ direction)
    {
        XYZ delta = segment.End - segment.Start;
        double length = delta.GetLength();

        if (length <= tolerance)
        {
            direction = XYZ.Zero;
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
        out XYZ startTangent,
        out XYZ endTangent)
    {
        startTangent = XYZ.Zero;
        endTangent = XYZ.Zero;

        if (!TryDirection(run[0], tolerance, out XYZ first)
            || !TryDirection(run[1], tolerance, out XYZ second)
            || !TryDirection(run[^1], tolerance, out XYZ last)
            || !TryDirection(run[^2], tolerance, out XYZ beforeLast))
        {
            return false;
        }

        startTangent = Rotate(first, -SignedTurn(first, second) * 0.5);
        endTangent = Rotate(last, SignedTurn(beforeLast, last) * 0.5);
        return true;
    }

    private static double SignedTurn(XYZ from, XYZ to) =>
        Math.Atan2(PlanarMath.CrossZ(from, to), from.DotProduct(to));

    private static XYZ Rotate(XYZ vector, double angle)
    {
        double cos = Math.Cos(angle);
        double sin = Math.Sin(angle);
        return new XYZ((vector.X * cos) - (vector.Y * sin), (vector.X * sin) + (vector.Y * cos), 0);
    }

    /// <summary>
    /// Пересечение касательных: угол должен лежать впереди начальной касательной и позади конечной,
    /// иначе дуга «вывернута» и острый угол её не описывает.
    /// </summary>
    private static bool TryTangentCorner(
        XYZ start,
        XYZ startTangent,
        XYZ end,
        XYZ endTangent,
        double tolerance,
        out XYZ corner)
    {
        corner = XYZ.Zero;
        XYZ? hit = PlanarMath.LineIntersection(start, startTangent, end, endTangent, tolerance);

        if (hit is null)
        {
            return false;
        }

        corner = hit;
        return (corner - start).DotProduct(startTangent) > tolerance
            && (corner - end).DotProduct(endTangent) < -tolerance;
    }

    private static List<WallContourSourceSegment> BoxShallowArc(
        long sourceId,
        double width,
        List<WallContourSourceSegment> run,
        XYZ chordStart,
        XYZ chordEnd,
        XYZ chordDirection,
        double maxBulge)
    {
        XYZ normal = new(-chordDirection.Y, chordDirection.X, 0);
        double signedBulge = 0;

        foreach (WallContourSourceSegment segment in run)
        {
            double deviation = (segment.End - chordStart).DotProduct(normal);

            if (Math.Abs(deviation) > Math.Abs(signedBulge))
            {
                signedBulge = deviation;
            }
        }

        if (Math.Abs(signedBulge) <= maxBulge)
        {
            // Выступ в пределах порога — дуга и есть своя хорда.
            return [new WallContourSourceSegment(sourceId, chordStart, chordEnd, chordDirection, width)];
        }

        XYZ offset = normal * signedBulge;
        XYZ riserStart = chordStart + offset;
        XYZ riserEnd = chordEnd + offset;
        XYZ riserDirection = signedBulge >= 0 ? normal : normal.Negate();

        return
        [
            new WallContourSourceSegment(sourceId, chordStart, riserStart, riserDirection, width),
            new WallContourSourceSegment(sourceId, riserStart, riserEnd, chordDirection, width),
            new WallContourSourceSegment(sourceId, riserEnd, chordEnd, riserDirection.Negate(), width)
        ];
    }
}
