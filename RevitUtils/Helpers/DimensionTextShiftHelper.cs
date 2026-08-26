using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Сдвиг переполненных подписей: концевые — вдоль линии наружу, внутренние — от референсов.</summary>
public static class DimensionTextShiftHelper
{
    private const double MmPerFt = 304.8;
    private const double SideEpsilon = 1e-9;

    private readonly record struct WidthRule(Func<string?, double> Measure, double ExtraGap, ILogger? Logger, ElementId DimensionId);

    private readonly record struct ShiftCandidate(
        string? ValueString,
        double Length,
        XYZ TextPosition,
        bool IncludeAlong,
        XYZ AlongOutward,
        XYZ AwayFromReferences,
        Action<XYZ> Assign);

    private readonly record struct ShiftPlacement(ShiftCandidate Candidate, double TextWidth, double Shift, XYZ Position);

    /// <summary>Сдвигает переполняющие подписи и при необходимости открывает транзакцию.</summary>
    public static void ShiftOverflowingEndTexts(Dimension dimension, Func<string?, double> measureModelWidthFt, double extraGapModelFt, XYZ? preferredAlong = null, ILogger? logger = null)
    {
        if (dimension is null)
        {
            logger?.LogWarning("Сдвиг текста размера отменён: передан null размер");
            return;
        }

        if (!dimension.IsValidObject)
        {
            logger?.LogWarning("Сдвиг текста размера отменён: размер невалиден (!IsValidObject)");
            return;
        }

        var rule = new WidthRule(measureModelWidthFt, extraGapModelFt, logger, dimension.Id);
        (XYZ origin, XYZ along) = ResolveCurveAxis(dimension, preferredAlong, rule.Logger);
        XYZ away = ResolveAwayFromReferences(dimension, along, rule.Logger) ?? XYZ.Zero;
        List<Action> writes = PlanWrites(dimension, rule, preferredAlong, origin, along, away);
        if (writes.Count == 0)
        {
            rule.Logger?.LogDebug("Размер {DimensionId}: сдвигов текста не запланировано", dimension.Id);
            return;
        }

        Document doc = dimension.Document;
        if (doc.IsModifiable)
        {
            Apply(dimension, writes, rule.Logger);
            return;
        }

        using Transaction transaction = new(doc);
        if (transaction.Start("Сдвинуть текст размера") != TransactionStatus.Started)
        {
            rule.Logger?.LogWarning("Размер {DimensionId}: не удалось открыть транзакцию сдвига текста", dimension.Id);
            return;
        }

        Apply(dimension, writes, rule.Logger);
        _ = transaction.Commit();
    }

    public static bool TrySetTextPosition(Dimension dimension, DimensionSegment? segment, XYZ position, bool requiresLeader, ILogger? logger)
    {
        try
        {
            if (requiresLeader)
            {
                EnableOffLineText(dimension, logger);
            }

            if (segment is not null)
            {
                segment.TextPosition = position;
            }
            else
            {
                dimension.TextPosition = position;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning("Размер {DimensionId}: не удалось установить позицию текста: {Message}", dimension.Id, ex.Message);
            return false;
        }
    }

    public static bool TryResetTextPosition(Dimension dimension, DimensionSegment? segment, ILogger? logger)
    {
        try
        {
            if (segment is not null)
            {
                segment.ResetTextPosition();
            }
            else
            {
                dimension.ResetTextPosition();
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning("Размер {DimensionId}: не удалось сбросить позицию текста: {Message}", dimension.Id, ex.Message);
            return false;
        }
    }

    private static List<Action> PlanWrites(
        Dimension dimension,
        WidthRule rule,
        XYZ? preferredAlong,
        XYZ origin,
        XYZ along,
        XYZ away)
    {
        List<DimensionSegment> segments = CollectValuedSegments(dimension, rule.Logger);
        var writes = new List<Action>();
        bool hasAway = !away.IsZeroLength();

        rule.Logger?.LogDebug(
            "Размер {DimensionId}: сегментов со значением {SegmentCount}, ось {Origin} + t*{Direction}, от референсов {Away}, отступ {ExtraGap:F3} ft",
            dimension.Id, segments.Count, origin, along, away, rule.ExtraGap);

        if (segments.Count == 0)
        {
            TryPlanWhole(dimension, AlignAlong(along, preferredAlong), XYZ.Zero, rule, writes);
            return writes;
        }

        if (segments.Count == 1)
        {
            TryPlanSegment(segments[0], AlignAlong(along, preferredAlong), XYZ.Zero, includeAlong: true, dimension, rule, writes, 0);
            return writes;
        }

        SortByAlong(segments, origin, along);
        int precedingShiftCount = 0;
        for (int index = 0; index < segments.Count; index++)
        {
            bool includeAlong = DimensionTextShiftDelta.IncludeAlong(index, segments.Count, hasAway);
            XYZ awayFromReferences = DimensionTextShiftDelta.IncludeAwayFromReferences(index, segments.Count)
                ? away
                : XYZ.Zero;
            DimensionTextShiftSide side = DimensionTextShiftSideResolver.Resolve(index, segments.Count, precedingShiftCount);
            XYZ alongOutward = includeAlong
                ? (side == DimensionTextShiftSide.Start ? along.Negate() : along)
                : XYZ.Zero;

            int plannedCount = writes.Count;
            TryPlanSegment(segments[index], alongOutward, awayFromReferences, includeAlong, dimension, rule, writes, index);
            if (writes.Count > plannedCount)
            {
                precedingShiftCount++;
            }
        }

        return writes;
    }

    private static void TryPlanWhole(
        Dimension dimension,
        XYZ alongOutward,
        XYZ away,
        WidthRule rule,
        List<Action> writes)
    {
        if (!dimension.Value.HasValue)
        {
            rule.Logger?.LogDebug("Размер {DimensionId}: у одиночного размера нет числового значения (Value == null), сдвиг не запланирован", dimension.Id);
            return;
        }

        Enqueue(
            dimension,
            new ShiftCandidate(
                dimension.ValueString,
                dimension.Value.Value,
                dimension.TextPosition,
                IncludeAlong: true,
                alongOutward,
                away,
                position => dimension.TextPosition = position),
            rule,
            writes,
            "Одиночный размер");
    }

    private static void TryPlanSegment(
        DimensionSegment segment,
        XYZ alongOutward,
        XYZ away,
        bool includeAlong,
        Dimension dimension,
        WidthRule rule,
        List<Action> writes,
        int segmentIndex)
    {
        if (!segment.Value.HasValue)
        {
            rule.Logger?.LogDebug("Размер {DimensionId}, сегмент #{Index}: нет числового значения (Value == null), сдвиг не запланирован", rule.DimensionId, segmentIndex);
            return;
        }

        Enqueue(
            dimension,
            new ShiftCandidate(
                segment.ValueString,
                segment.Value.Value,
                segment.TextPosition,
                includeAlong,
                alongOutward,
                away,
                position => segment.TextPosition = position),
            rule,
            writes,
            $"Сегмент #{segmentIndex}");
    }

    private static void Enqueue(Dimension dimension, ShiftCandidate candidate, WidthRule rule, List<Action> writes, string targetDescription)
    {
        ShiftPlacement? placement = TryCalculatePlacement(candidate, rule, targetDescription);
        if (placement is null)
        {
            return;
        }

        EnqueuePlacement(dimension, placement.Value, rule, writes, targetDescription);
    }

    private static ShiftPlacement? TryCalculatePlacement(ShiftCandidate candidate, WidthRule rule, string targetDescription)
    {
        double textWidth = rule.Measure(candidate.ValueString);
        if (textWidth <= 0.0)
        {
            rule.Logger?.LogDebug(
                "Размер {DimensionId}, {Target}, подпись «{Value}»: измеренная ширина текста <= 0 ({TextWidth:F3} ft), сдвиг не запланирован",
                rule.DimensionId, targetDescription, candidate.ValueString, textWidth);
            return null;
        }

        if (textWidth <= candidate.Length)
        {
            rule.Logger?.LogDebug(
                "Размер {DimensionId}, {Target}, подпись «{Value}»: ширина текста {TextWidth:F3} ft ({TextWidthMm:F0} мм) <= длина сегмента {Length:F3} ft ({LengthMm:F0} мм) — не переполняет, текст остаётся на месте",
                rule.DimensionId, targetDescription, candidate.ValueString, textWidth, textWidth * MmPerFt, candidate.Length, candidate.Length * MmPerFt);
            return null;
        }

        double shift = (candidate.Length / 2) + (textWidth / 2) + rule.ExtraGap;
        XYZ position = candidate.TextPosition + (candidate.AwayFromReferences * shift);
        if (candidate.IncludeAlong)
        {
            position += candidate.AlongOutward * shift;
        }
        return new ShiftPlacement(candidate, textWidth, shift, position);
    }

    private static void EnqueuePlacement(Dimension dimension, ShiftPlacement placement, WidthRule rule, List<Action> writes, string targetDescription)
    {
        ShiftCandidate candidate = placement.Candidate;
        rule.Logger?.LogDebug(
            "Размер {DimensionId}, {Target}, подпись «{Value}»: ширина текста {TextWidth:F3} ft ({TextWidthMm:F0} мм) > длина сегмента {Length:F3} ft ({LengthMm:F0} мм) — сдвиг {Shift:F3} ft ({ShiftMm:F0} мм), вдоль {IncludeAlong}: {OldPosition} -> {NewPosition}",
            rule.DimensionId, targetDescription, candidate.ValueString, placement.TextWidth, placement.TextWidth * MmPerFt, candidate.Length, candidate.Length * MmPerFt, placement.Shift, placement.Shift * MmPerFt,
            candidate.IncludeAlong, candidate.TextPosition, placement.Position);
        writes.Add(() => ApplyPlacement(dimension, placement, rule.Logger));
    }

    private static void ApplyPlacement(Dimension dimension, ShiftPlacement placement, ILogger? logger)
    {
        if (!placement.Candidate.AwayFromReferences.IsZeroLength())
        {
            EnableOffLineText(dimension, logger);
        }

        placement.Candidate.Assign(placement.Position);
    }

    private static XYZ? ResolveAwayFromReferences(Dimension dimension, XYZ along, ILogger? logger)
    {
        if (dimension.Curve is not Line curve)
        {
            return null;
        }

        XYZ perp = along.CrossProduct(XYZ.BasisZ);
        if (perp.IsZeroLength())
        {
            logger?.LogDebug("Размер {DimensionId}: не удалось построить перпендикуляр к оси, сдвиг от референсов отключён", dimension.Id);
            return null;
        }

        perp = perp.Normalize();
        XYZ linePoint = curve.IsBound
            ? (curve.GetEndPoint(0) + curve.GetEndPoint(1)) * 0.5
            : curve.Origin;
        double toward = 0;
        int hits = 0;
        foreach (Reference reference in dimension.References)
        {
            XYZ? point = TryReferencePoint(dimension.Document, reference);
            if (point is null)
            {
                continue;
            }

            toward += (point - linePoint).DotProduct(perp);
            hits++;
        }

        if (hits == 0 || Math.Abs(toward) < SideEpsilon)
        {
            logger?.LogDebug(
                "Размер {DimensionId}: сторона референсов не определена (hits {Hits}, toward {Toward:F4}), сдвиг от референсов отключён",
                dimension.Id, hits, toward);
            return null;
        }

        XYZ away = toward > 0 ? perp.Negate() : perp;
        logger?.LogDebug("Размер {DimensionId}: сдвиг от референсов {Away}", dimension.Id, away);
        return away;
    }

    // Сторона «от референсов»: только PlanarFace.Origin (боковые грани стен на плане).
    // Не-PlanarFace → null, перпендикуляр выключается. Спека сдвига текста.
    private static XYZ? TryReferencePoint(Document doc, Reference reference)
    {
        try
        {
            return (doc.GetElement(reference)?.GetGeometryObjectFromReference(reference) as PlanarFace)?.Origin;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }

    private static (XYZ Origin, XYZ Along) ResolveCurveAxis(Dimension dimension, XYZ? preferredAlong, ILogger? logger)
    {
        if (dimension.Curve is Line curve)
        {
            XYZ origin = curve.IsBound ? curve.GetEndPoint(0) : curve.Origin;
            return (origin, curve.Direction);
        }

        logger?.LogDebug("Размер {DimensionId}: Curve не является Line, используется базовая ось", dimension.Id);
        return (XYZ.Zero, preferredAlong ?? XYZ.BasisX);
    }

    private static XYZ AlignAlong(XYZ along, XYZ? preferredAlong)
        => preferredAlong is null || along.DotProduct(preferredAlong) >= 0 ? along : along.Negate();

    private static List<DimensionSegment> CollectValuedSegments(Dimension dimension, ILogger? logger)
    {
        var segments = new List<DimensionSegment>();
        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (segment.Value.HasValue)
            {
                segments.Add(segment);
            }
            else
            {
                logger?.LogDebug("Размер {DimensionId}: сегмент без значения (Value == null), пропущен", dimension.Id);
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

    private static void Apply(Dimension dimension, List<Action> writes, ILogger? logger)
    {
        foreach (Action write in writes)
        {
            try
            {
                write();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger?.LogWarning("Размер {DimensionId}: не удалось применить сдвиг текста: {Message}", dimension.Id, ex.Message);
            }
        }
    }

    // Критично: DIM_LEADER (+ HasLeader, где свойство есть в API) до TextPosition. Без выноски
    // Revit проецирует текст обратно на dimension.Curve — сдвиг от референсов пропадает.
    private static void EnableOffLineText(Dimension dimension, ILogger? logger)
    {
        bool leaderEnabled = TryEnableDimLeader(dimension, logger);

#if !REVIT2019
        try
        {
            dimension.HasLeader = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // У цепочки HasLeader может бросить исключение — DIM_LEADER на типе уже выставлен (спека сдвига текста).
            logger?.LogDebug("Размер {DimensionId}: HasLeader недоступен: {Message}", dimension.Id, ex.Message);
        }
#else
        // В API Revit 2019 свойства Dimension.HasLeader нет — выноску включает только параметр
        // DIM_LEADER выше. Без него Revit вернёт подпись обратно на линию размера.
        if (leaderEnabled)
        {
            logger?.LogDebug("Размер {DimensionId}: Revit 2019 — Dimension.HasLeader в API отсутствует, выноска включена через DIM_LEADER", dimension.Id);
        }
        else
        {
            logger?.LogError(
                "Размер {DimensionId}: Revit 2019 — Dimension.HasLeader в API отсутствует, параметр DIM_LEADER не выставлен: подпись будет спроецирована обратно на линию размера",
                dimension.Id);
        }
#endif
    }

    private static bool TryEnableDimLeader(Dimension dimension, ILogger? logger)
    {
        try
        {
            Parameter? leader = dimension.DimensionType.get_Parameter(BuiltInParameter.DIM_LEADER)
                ?? dimension.get_Parameter(BuiltInParameter.DIM_LEADER);
            return leader is { StorageType: StorageType.Integer, IsReadOnly: false } && leader.Set(1);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogDebug("Размер {DimensionId}: DIM_LEADER не включён: {Message}", dimension.Id, ex.Message);
            return false;
        }
    }
}
