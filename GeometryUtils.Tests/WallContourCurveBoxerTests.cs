using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="WallContourCurveBoxer"/>: дуга заменяется описанными прямыми сторонами.
/// Пороги — боевые из DimensionThresholds (мм).
/// </summary>
public sealed class WallContourCurveBoxerTests
{
    private const double MaxBulge = 500.0;   // ContourCollinearPerpMm
    private const double MinTurnSin = 0.5;   // ContourMinTurnSin, sin 30°
    private const double Tolerance = 1e-9;

    /// <summary>Тесселяция дуги радиуса R от угла startDeg до endDeg вокруг центра.</summary>
    private static List<WallContourSourceSegment> Arc(
        long id, double cx, double cy, double radius, double startDeg, double endDeg, int chords)
    {
        var points = new List<TopologyPoint>(chords + 1);

        for (int index = 0; index <= chords; index++)
        {
            double angle = (startDeg + ((endDeg - startDeg) * index / chords)) * Math.PI / 180.0;
            points.Add(new TopologyPoint(cx + (radius * Math.Cos(angle)), cy + (radius * Math.Sin(angle))));
        }

        var segments = new List<WallContourSourceSegment>(chords);

        for (int index = 0; index < chords; index++)
        {
            TopologyPoint delta = points[index + 1] - points[index];
            segments.Add(new WallContourSourceSegment(
                id, points[index], points[index + 1], delta / delta.Length));
        }

        return segments;
    }

    /// <summary>Дуга в углу здания: 15 хорд → две стороны, сходящиеся в остром углу по касательным.</summary>
    [Fact]
    public void BoxCurvedRuns_CornerArc_ReturnsTangentCorner()
    {
        // Скругление радиусом 2000 в углу (0,0): от (2000,0) до (0,2000), центр (0,0).
        // Касательные вертикальна и горизонтальна → угол в (2000,2000).
        List<WallContourSourceSegment> arc = Arc(7, 0, 0, 2000, 0, 90, 15);

        IReadOnlyList<WallContourSourceSegment> result =
            WallContourCurveBoxer.BoxCurvedRuns(arc, MaxBulge, MinTurnSin, Tolerance);

        Assert.Equal(2, result.Count);
        Assert.All(result, segment => Assert.Equal(7, segment.SourceId));
        Assert.Equal(2000, result[0].Start.X, 3);
        Assert.Equal(0, result[0].Start.Y, 3);
        Assert.Equal(2000, result[0].End.X, 3);
        Assert.Equal(2000, result[0].End.Y, 3);
        Assert.Equal(0, result[1].End.X, 3);
        Assert.Equal(2000, result[1].End.Y, 3);
    }

    /// <summary>
    /// Апсида шире 90°: касательные разошлись бы шипом далеко от дуги → описанный
    /// полупрямоугольник, полка на глубине выступа.
    /// Геометрия стены 321466 TsetProject1 (R≈9496, поворот ≈134°): линия не строилась вовсе.
    /// </summary>
    [Fact]
    public void BoxCurvedRuns_ApseArcWiderThanRightAngle_ReturnsHalfRectangleAtBulgeDepth()
    {
        // Радиус 9496, сектор 23°..157° → хорда ~17500 вдоль X, стрелка ~5830 по Y.
        List<WallContourSourceSegment> arc = Arc(9, 0, 0, 9496, 157, 23, 40);
        double expectedBulge = 9496 - (9496 * Math.Cos(67.0 * Math.PI / 180.0));

        IReadOnlyList<WallContourSourceSegment> result =
            WallContourCurveBoxer.BoxCurvedRuns(arc, MaxBulge, MinTurnSin, Tolerance);

        Assert.Equal(3, result.Count);
        Assert.All(result, segment => Assert.Equal(9, segment.SourceId));
        Assert.Equal(arc[0].Start.X, result[0].Start.X, 3);
        Assert.Equal(arc[^1].End.X, result[2].End.X, 3);

        // Полка на глубине выступа, параллельна хорде.
        double shelfDepth = result[1].Start.Y - arc[0].Start.Y;
        Assert.Equal(expectedBulge, shelfDepth, 1);
        Assert.Equal(result[1].Start.Y, result[1].End.Y, 6);

        // Стойки перпендикулярны полке.
        Assert.Equal(result[0].Start.X, result[0].End.X, 6);
        Assert.Equal(result[2].Start.X, result[2].End.X, 6);
    }

    /// <summary>Выступ мельче порога — дуга и есть своя хорда, одна сторона.</summary>
    [Fact]
    public void BoxCurvedRuns_BulgeBelowThreshold_CollapsesToChord()
    {
        // Радиус 100000, сектор 88°..92° → стрелка ~61 мм < MaxBulge.
        List<WallContourSourceSegment> arc = Arc(11, 0, 0, 100000, 92, 88, 20);

        IReadOnlyList<WallContourSourceSegment> result =
            WallContourCurveBoxer.BoxCurvedRuns(arc, MaxBulge, MinTurnSin, Tolerance);

        WallContourSourceSegment chord = Assert.Single(result);
        Assert.Equal(arc[0].Start.X, chord.Start.X, 6);
        Assert.Equal(arc[^1].End.X, chord.End.X, 6);
    }

    /// <summary>Прямые стены (один участок на источник) проходят насквозь без изменений.</summary>
    [Fact]
    public void BoxCurvedRuns_StraightSources_Unchanged()
    {
        List<WallContourSourceSegment> segments =
        [
            new(1, new TopologyPoint(0, 0), new TopologyPoint(4000, 0), new TopologyPoint(1, 0)),
            new(2, new TopologyPoint(4000, 0), new TopologyPoint(4000, 3000), new TopologyPoint(0, 1))
        ];

        IReadOnlyList<WallContourSourceSegment> result =
            WallContourCurveBoxer.BoxCurvedRuns(segments, MaxBulge, MinTurnSin, Tolerance);

        Assert.Equal(segments, result);
    }

    /// <summary>Разорванная цепочка одного источника — не дуга, трогать нельзя.</summary>
    [Fact]
    public void BoxCurvedRuns_DisconnectedRun_Unchanged()
    {
        List<WallContourSourceSegment> segments =
        [
            new(3, new TopologyPoint(0, 0), new TopologyPoint(1000, 0), new TopologyPoint(1, 0)),
            new(3, new TopologyPoint(5000, 0), new TopologyPoint(6000, 0), new TopologyPoint(1, 0))
        ];

        IReadOnlyList<WallContourSourceSegment> result =
            WallContourCurveBoxer.BoxCurvedRuns(segments, MaxBulge, MinTurnSin, Tolerance);

        Assert.Equal(2, result.Count);
        Assert.Equal(segments, result);
    }
}
