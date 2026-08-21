using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Сдвиг подписей линейного размера вдоль его кривой: концы цепочки наружу, середина без изменений.</summary>
public static class DimensionTextShiftHelper
{
    private readonly record struct WidthRule(Func<string?, double> Measure, double ExtraGap);

    private readonly record struct ShiftCandidate(string? ValueString, double Length, XYZ TextPosition, XYZ ShiftDirection, Action<XYZ> Assign);

    /// <summary>Сдвигает переполняющие концевые подписи вдоль dimension.Curve; при необходимости открывает транзакцию.</summary>
    public static void ShiftOverflowingEndTexts(Dimension dimension, Func<string?, double> measureModelWidthFt, double extraGapModelFt, XYZ? preferredAlong = null)
    {
        if (dimension is null || !dimension.IsValidObject)
        {
            return;
        }

        var rule = new WidthRule(measureModelWidthFt, extraGapModelFt);
        List<Action> writes = PlanWrites(dimension, rule, preferredAlong);
        if (writes.Count == 0)
        {
            return;
        }

        Document doc = dimension.Document;
        if (doc.IsModifiable)
        {
            Apply(writes);
            return;
        }

        using Transaction transaction = new(doc);
        if (transaction.Start("Сдвинуть текст размера") != TransactionStatus.Started)
        {
            return;
        }

        Apply(writes);
        _ = transaction.Commit();
    }

    private static List<Action> PlanWrites(Dimension dimension, WidthRule rule, XYZ? preferredAlong)
    {
        (XYZ origin, XYZ along) = ResolveCurveAxis(dimension, preferredAlong);
        List<DimensionSegment> segments = CollectValuedSegments(dimension);
        var writes = new List<Action>();

        if (segments.Count == 0)
        {
            TryPlanWhole(dimension, AlignAlong(along, preferredAlong), rule, writes);
            return writes;
        }

        if (segments.Count == 1)
        {
            TryPlanSegment(segments[0], AlignAlong(along, preferredAlong), rule, writes);
            return writes;
        }

        SortByAlong(segments, origin, along);
        TryPlanSegment(segments[0], along.Negate(), rule, writes);
        TryPlanSegment(segments[^1], along, rule, writes);
        return writes;
    }

    private static void TryPlanWhole(Dimension dimension, XYZ shiftDirection, WidthRule rule, List<Action> writes)
    {
        if (!dimension.Value.HasValue)
        {
            return;
        }

        TryEnqueue(
            new ShiftCandidate(dimension.ValueString, dimension.Value.Value, dimension.TextPosition, shiftDirection, position => dimension.TextPosition = position),
            rule,
            writes);
    }

    private static void TryPlanSegment(DimensionSegment segment, XYZ shiftDirection, WidthRule rule, List<Action> writes)
    {
        if (!segment.Value.HasValue)
        {
            return;
        }

        TryEnqueue(
            new ShiftCandidate(segment.ValueString, segment.Value.Value, segment.TextPosition, shiftDirection, position => segment.TextPosition = position),
            rule,
            writes);
    }

    private static void TryEnqueue(ShiftCandidate candidate, WidthRule rule, List<Action> writes)
    {
        double textWidth = rule.Measure(candidate.ValueString);
        if (textWidth <= candidate.Length)
        {
            return;
        }

        XYZ position = candidate.TextPosition
            + (candidate.ShiftDirection * ((candidate.Length / 2) + (textWidth / 2) + rule.ExtraGap));
        writes.Add(() => candidate.Assign(position));
    }

    private static (XYZ Origin, XYZ Along) ResolveCurveAxis(Dimension dimension, XYZ? preferredAlong)
    {
        if (dimension.Curve is Line { IsBound: true } curve)
        {
            return (curve.GetEndPoint(0), curve.Direction);
        }

        return (XYZ.Zero, preferredAlong ?? XYZ.BasisX);
    }

    private static XYZ AlignAlong(XYZ along, XYZ? preferredAlong)
        => preferredAlong is null || along.DotProduct(preferredAlong) >= 0 ? along : along.Negate();

    private static List<DimensionSegment> CollectValuedSegments(Dimension dimension)
    {
        var segments = new List<DimensionSegment>();
        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (segment.Value.HasValue)
            {
                segments.Add(segment);
            }
        }

        return segments;
    }

    private static void SortByAlong(List<DimensionSegment> segments, XYZ origin, XYZ along)
    {
        segments.Sort((left, right) =>
            (left.TextPosition - origin).DotProduct(along)
                .CompareTo((right.TextPosition - origin).DotProduct(along)));
    }

    private static void Apply(List<Action> writes)
    {
        foreach (Action write in writes)
        {
            write();
        }
    }
}
