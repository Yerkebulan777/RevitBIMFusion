using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegmentData(double Length, LabelPoint Origin, LabelPoint Text, LabelMetrics Metrics, int CharCount);

internal sealed class TextLayoutPreparation<TRoom>(RoomPointIndex<TRoom> rooms)
    where TRoom : class
{
    internal sealed record Chain(int FirstId, int ChainId, string Key, LabelPoint Along, LabelPoint Normal);

    internal static List<LayoutLabel> Prepare(Chain chain, IReadOnlyList<TextLayoutSegmentData> segments)
    {
        var labels = new List<LayoutLabel>(segments.Count);
        for (int sequence = 0; sequence < segments.Count; sequence++)
        {
            TextLayoutSegmentData segment = segments[sequence];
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
            });
        }

        return labels;
    }

    internal static List<LayoutLabel> Forecast(ChainFact fact, LabelMetrics glyph, LabelPoint normal)
    {
        var along = new LabelPoint(fact.Dx, fact.Dy);
        TextLayoutSegmentData[] segments = [.. PlanTextForecast.BuildLabels(fact, glyph).Select(label =>
            new TextLayoutSegmentData(label.Length, label.Origin, label.DefaultPosition, glyph.WithVisibleTextWidth(new VisibleText(label.CharCount, Overridden: false)), label.CharCount))];
        var chain = new Chain(0, 0, "plan#" + fact.TraceId, along, normal);
        return Prepare(chain, segments);
    }

    internal TRoom? FindRoomAt(LabelPoint point) => rooms.FindRoomAt(point);
}
