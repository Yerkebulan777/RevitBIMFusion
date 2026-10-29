using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegmentData(double Length, LabelPoint Origin, LabelPoint Text, LabelMetrics Metrics, int CharCount);

internal sealed class TextLayoutPreparation<TRoom>(RoomPointIndex<TRoom> rooms, bool hasPlacedRooms, bool verifyRooms = false)
    where TRoom : class
{
    internal const int ProbeSampleStep = 50;

    internal sealed record Chain(int FirstId, int ChainId, string Key, LabelPoint Along, LabelPoint Normal);

    private static readonly (double X, double Y)[] RoomProbes = [.. Enumerable.Range(0, 8).Select(static i =>
        (Math.Cos(Math.PI / 4 * i), Math.Sin(Math.PI / 4 * i)))];
    private readonly Dictionary<(TRoom Home, double X, double Y), bool> _nearRoom = [];
    private readonly System.Diagnostics.Stopwatch _roomQueryTime = new();

    internal int RoomQueries { get; private set; }

    internal double RoomMs => _roomQueryTime.Elapsed.TotalMilliseconds;

    internal List<(LabelPoint Point, TRoom? Indexed, bool Segment)> Samples { get; } = [];

    internal (List<LayoutLabel> Labels, TRoom?[] Homes) Prepare(Chain chain, IReadOnlyList<TextLayoutSegmentData> segments, bool sampleSegments)
    {
        TRoom?[] homes = [.. segments.Select(segment => FindRoomAt(segment.Origin, segment: sampleSegments))];
        bool[] inRoom = [.. homes.Select(static home => home is not null)];
        int[] order = [.. Enumerable.Range(0, segments.Count)];
        var labels = new List<LayoutLabel>(segments.Count);
        for (int sequence = 0; sequence < segments.Count; sequence++)
        {
            TextLayoutSegmentData segment = segments[sequence];
            TRoom? home = homes[sequence];
            AlongDirection roomAlong = AlongDirection.None;
            if (home is null && hasPlacedRooms && LabelRoomAlongProbe.IsRoomNearby(inRoom, order, sequence))
            {
                (home, roomAlong) = LabelRoomAlongProbe.FindNearestRoom(
                    segment.Origin,
                    chain.Along,
                    UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm),
                    UnitManager.MmToFoot(DimensionThresholds.AlongProbeStepMm) * LabelRoomAlongProbe.MaxAlongProbeMultiples,
                    point => FindRoomAt(point));
                homes[sequence] = home;
            }

            labels.Add(new LayoutLabel(
                chain.FirstId + sequence,
                chain.ChainId,
                sequence,
                segment.Length,
                segment.Origin,
                segment.Text,
                chain.Along,
                chain.Normal,
                segment.Metrics.Width,
                segment.Metrics.Height,
                segment.Metrics.BottomPad,
                chain.Key,
                segment.CharCount)
            {
                GlyphLift = segment.Metrics.GlyphLift,
                RoomAlong = roomAlong,
                RoomRules = this,
                HomeRoom = home,
                StaysInRoom = home is not null ? point => IsNearHomeRoom(point, home)
                    : hasPlacedRooms ? null
                    : LayoutLabel.AnyPoint,
            });
        }

        return (labels, homes);
    }

    internal List<LayoutLabel> Forecast(ChainFact fact, LabelMetrics glyph, LabelPoint normal)
    {
        var along = new LabelPoint(fact.Dx, fact.Dy);
        TextLayoutSegmentData[] segments = [.. PlanTextForecast.BuildLabels(fact, glyph).Select(label =>
            new TextLayoutSegmentData(label.Length, label.Origin, label.DefaultPosition, glyph.WithVisibleTextWidth(new VisibleText(label.CharCount, Overridden: false)), label.CharCount))];
        var chain = new Chain(0, 0, "plan#" + fact.TraceId, along, normal);
        return Prepare(chain, segments, sampleSegments: false).Labels;
    }

    internal TRoom? FindRoomAt(LabelPoint point, bool segment = false)
    {
        RoomQueries++;
        _roomQueryTime.Start();
        TRoom? id = rooms.FindRoomAt(point);
        _roomQueryTime.Stop();
        if (verifyRooms && (segment || RoomQueries % ProbeSampleStep == 0))
        {
            Samples.Add((point, id, segment));
        }

        return id;
    }

    private bool IsNearHomeRoom(LabelPoint point, TRoom home)
    {
        if (!_nearRoom.TryGetValue((home, point.X, point.Y), out bool near))
        {
            near = _nearRoom[(home, point.X, point.Y)] = ProbeNearbyRoom(point, home);
        }

        return near;
    }

    private bool ProbeNearbyRoom(LabelPoint point, TRoom home)
    {
        if (FindRoomAt(point) is { } found && EqualityComparer<TRoom>.Default.Equals(found, home))
        {
            return true;
        }

        double reach = UnitManager.MmToFoot(LabelLayoutConfig.RoomProbeMm);
        foreach ((double x, double y) in RoomProbes)
        {
            if (FindRoomAt(new LabelPoint(point.X + (reach * x), point.Y + (reach * y))) is { } nearby && EqualityComparer<TRoom>.Default.Equals(nearby, home))
            {
                return true;
            }
        }

        return false;
    }
}
