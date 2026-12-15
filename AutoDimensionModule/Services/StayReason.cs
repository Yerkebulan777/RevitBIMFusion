using AutoDimensionModule.Core;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal enum StayKind
{
    Parallel,
    Perp,
    Along,
    Axis,
    Shift,
    PairScore,
    LineScore,
}

/// <summary>
/// Why a merge pair stayed apart. <see cref="Text"/> is the journal wording; the rest feeds the per-line tally,
/// so nothing parses the text back. Joined reasons keep the first one's kind and miss.
/// </summary>
internal sealed record StayReason(StayKind Kind, string Text, string Detail = "", double Miss = double.MaxValue, string? ThresholdKey = null)
{
    internal string Code => Kind switch
    {
        StayKind.Perp => "offset",
        StayKind.Along => "gap",
        StayKind.Axis or StayKind.Shift => "wall",
        StayKind.PairScore => "pair-score",
        StayKind.LineScore => "line-score",
        _ => "par",
    };

    // Perpendicular lines are neighbours in the square index only; they can never merge, so they are not journaled.
    internal bool CanMerge => Kind != StayKind.Parallel;

    internal static StayReason NotParallel(string degrees) => new(StayKind.Parallel, "par " + degrees + "deg");

    internal static StayReason PerpOver(string gap, string limit) => Over(StayKind.Perp, "perp", gap, limit);

    internal static StayReason AlongOver(string gap, string limit) => Over(StayKind.Along, "along", gap, limit);

    internal static StayReason Axis(string perp, string wallMiss) => new(StayKind.Axis, "axis " + perp + " [" + wallMiss + "]");

    internal static StayReason Shift(string miss) => new(StayKind.Shift, "shift " + miss);

    // Соседние элементы двух линий вдоль оси ближе DuplicateShortSegmentMaxMm: предел пролёта склейки (MergeSpanRule).
    internal static StayReason Span(OppositeSegment segment)
    {
        string detail = DimLineLogText.FormatMillimeters(segment.SegmentMm) + "<" + DimLineLogText.FormatMillimeters(DimensionThresholds.DuplicateShortSegmentMaxMm);
        return new(StayKind.Axis, "side-segment " + segment.First + "/" + segment.Second + " " + detail, detail,
            DimensionThresholds.DuplicateShortSegmentMaxMm - segment.SegmentMm);
    }

    internal static StayReason PairScore(string total, string minimum, string tail) => Under(StayKind.PairScore, "pair-score", total, minimum, tail);

    internal static StayReason LineScore(string total, string minimum, string tail) => Under(StayKind.LineScore, "line-score", total, minimum, tail);

    internal StayReason AsUpperBound(string pairContext) => this with { Text = "upper-bound " + Text + pairContext };

    internal static StayReason Append(StayReason? joined, StayReason next, string separator)
        => joined is null ? next : joined with { Text = joined.Text + separator + next.Text };

    // Plain limit misses differ only in pair and value, so they share one journal row per limit.
    private static StayReason Over(StayKind kind, string word, string got, string limit)
    {
        (string detail, double miss) = Measure(got, '>', limit);
        return new(kind, word + " " + got + ">" + limit, detail, miss, word + ">" + limit);
    }

    private static StayReason Under(StayKind kind, string word, string got, string minimum, string tail)
    {
        (string detail, double miss) = Measure(got, '<', minimum);
        return new(kind, word + " " + got + "<" + minimum + tail, detail, miss);
    }

    // "2470" > "1250" → ("2470>1250", 1220): how far the value is past the limit; unparsable numbers give no detail.
    private static (string Detail, double Miss) Measure(string got, char mark, string limit)
        => double.TryParse(got, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && double.TryParse(limit, NumberStyles.Float, CultureInfo.InvariantCulture, out double bound)
            ? (got + mark + limit, mark == '>' ? value - bound : bound - value)
            : (string.Empty, double.MaxValue);
}
