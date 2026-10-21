using System.Globalization;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

// Рамка подписи одного типа размера, фт. Опорная точка — TextPosition (или ось размера после AnchoredAtLine).
// Поперёк вверх от опоры: GlyphLift до низа глифа; рамка = BottomPad + глиф + TopPad = Height, низ рамки на GlyphLift − BottomPad.
internal readonly record struct LabelMetrics(double Height, double Width, double BottomPad = 0)
{
    // Подъём низа глифа над опорной точкой.
    internal double GlyphLift { get; init; }
    // TEXT_DIST_TO_LINE × масштаб, ≥ 0: расстояние от оси размера до штатного TextPosition.
    internal double TextToLineDistance { get; init; }
    internal double SidePad { get; init; }
    internal double TopPad { get; init; }

    // Опора — ось размера, а не TextPosition: подъём не меньше отступа текста типа.
    internal LabelMetrics AnchoredAtLine(double textToLineDistance)
        => this with { GlyphLift = Math.Max(GlyphLift, Math.Max(0, textToLineDistance)) };
}


/// <summary>Видимый текст размера: число символов и признак ValueOverride.</summary>
internal readonly record struct VisibleText(int CharCount, bool Overridden)
{
    /// <summary>Текст пустой или не прочитался — эталона нет.</summary>
    internal bool IsEmpty => CharCount == 0;
}

internal static class LabelLayoutConfig
{
    internal const double FontAspectRatio = 0.65;
    internal const double SampleCharCount = 3;

    // GlyphLift от TextPosition: TEXT_DIST_TO_LINE уже в TextPosition.
    internal const double GlyphLiftHeightFactor = 0.3;
    internal const double FirstAlongHeightFactor = 1.25;
    internal const double AlongPitchHeightFactor = 0.5;
    internal const double SegmentEndGapHeightFactor = 0.5;
    internal const double RowPitchHeightFactor = 1.5;

    // Столбик: засечки соседей ближе этой доли ширины рамки…
    internal const double DenseSpacingWidthFactor = 0.5;

    // Мин. CharCount для Stackable без порога плотности (двузначные и длиннее).
    internal const int DenseCharCount = 2;

    // Размещение ёлочкой (± AlongPitch); с DenseCharCount не смешивать.
    internal const int HerringboneMinCharCount = 3;

    internal static bool UsesHerringbone(int charCount) => charCount >= HerringboneMinCharCount;

    // По бокам — ReferencePadFactor; снизу глифа — ReferenceVerticalPadFactor, сверху — ReferenceTopPadFactor.
    internal const double ReferencePadFactor = 0.03;
    internal const double ReferenceTopPadFactor = 0.03;
    internal const double ReferenceVerticalPadFactor = 0.3;
    internal const double ReferenceHeightFactor = 1 + ReferenceTopPadFactor + ReferenceVerticalPadFactor;

    // Центр рамки считается в помещении, если оно ближе этого расстояния (проба по кругу).
    internal const double RoomProbeMm = 150;

    internal const double GeometryTolerance = 1e-9;
    internal const double SpatialCellHeightFactor = 8;
    internal const double ApplyTolerance = 1e-4;

    // Длины ближе CornerJoinMm показывают одно значение.
    internal static double SameValueTolerance => UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
    internal static double MinLineNeighborLength => UnitManager.MmToFoot(DimensionThresholds.TextLineMinNeighborLengthMm);

    internal static double SpatialCellSize(double labelHeight) => labelHeight * SpatialCellHeightFactor;

    internal const int MaxAlongSteps = 9;
    internal const int MaxRows = 7;

    // Край группы у длинного: шагов вдоль в каждом ряду, рядов до обратной стороны, шагов на линии к длинному.
    internal const int EdgeAlongSteps = 5;
    internal const int EdgeNearRows = 3;
    internal const int EdgeLineSteps = 3;

    internal static double DefaultAlongPitch(double proxyHeight) => proxyHeight * AlongPitchHeightFactor;

    internal static double AlongOffset(int step, double height, double alongPitch) =>
        step <= 0 ? 0 : (height * FirstAlongHeightFactor) + ((step - 1) * alongPitch);

    internal static double RowOffset(int row, double rowPitch) =>
        row <= 0 ? 0 : row * rowPitch;

    internal static double DefaultRowPitch(double proxyHeight) => proxyHeight * RowPitchHeightFactor;

    internal static double DistanceFromDefault(double alongShift, double rowShift, double alongPitch, double rowPitch)
    {
        double alongNorm = alongPitch > GeometryTolerance ? Math.Abs(alongShift) / alongPitch : 0;
        double rowNorm = rowPitch > GeometryTolerance ? Math.Abs(rowShift) / rowPitch : 0;
        return Math.Max(alongNorm, rowNorm);
    }

    // ValueOverride заменяет значение. Пустое — эталона нет.
    internal static VisibleText ReadVisibleText(string? valueString, string? prefix, string? suffix, string? valueOverride)
    {
        bool overridden = valueOverride is { Length: > 0 };
        int value = overridden ? valueOverride!.Length : valueString?.Length ?? 0;
        return value == 0 ? default : new VisibleText(value + (prefix?.Length ?? 0) + (suffix?.Length ?? 0), overridden);
    }

    // Override — по точной длине. Иначе 2…5 символов.
    internal static double SampleChars(VisibleText text) =>
        text.Overridden ? text.CharCount : Math.Min(Math.Max(text.CharCount, 2), 5);

    // Ширина N символов и запас pad с обеих сторон. Рамка по середине W.
    internal static double ReferenceWidth(double sampleWidth, VisibleText text, double pad) =>
        (sampleWidth * SampleChars(text) / SampleCharCount) + (2 * pad);

    internal static LabelMetrics CreateMetrics(double glyphHeight, double widthFactor = 1, double typeOffset = 0)
    {
        if (!(glyphHeight > 0) || double.IsInfinity(glyphHeight))
        {
            throw new InvalidOperationException("Не читается TEXT_SIZE (или ≤ 0).");
        }

        if (!(widthFactor > 0) || double.IsInfinity(widthFactor))
        {
            throw new InvalidOperationException("Не читается TEXT_WIDTH_SCALE (или ≤ 0).");
        }

        double side = glyphHeight * ReferencePadFactor;
        double top = glyphHeight * ReferenceTopPadFactor;
        // Отступ текста типа входит в нижний пад и высоту поровну: верх эталона стоит, низ опускается.
        double bottom = (glyphHeight * ReferenceVerticalPadFactor) + Math.Max(0, typeOffset);
        return new LabelMetrics(glyphHeight + top + bottom, glyphHeight * FontAspectRatio * SampleCharCount * widthFactor, bottom) { SidePad = side, TopPad = top, TextToLineDistance = Math.Max(0, typeOffset) };
    }

}

internal static class LabelChainKeys
{
    internal static int[] OrderByAlong(IReadOnlyList<LabelPoint> centers, LabelPoint along) =>
        [.. Enumerable.Range(0, centers.Count)
            .OrderBy(index => centers[index].Dot(along))
            .ThenBy(index => centers[index].X)
            .ThenBy(index => centers[index].Y)
            .ThenBy(index => index)];

    internal static string FromSource(string sourceUniqueId, LabelPoint along, IReadOnlyList<LabelPoint> centers)
        => FromSource(sourceUniqueId, along, centers, OrderByAlong(centers, along));

    // order — уже OrderByAlong; иначе пересчёт.
    internal static string FromSource(
        string sourceUniqueId,
        LabelPoint along,
        IReadOnlyList<LabelPoint> centers,
        IReadOnlyList<int> order)
    {
        LabelPoint first = centers[order[0]];
        LabelPoint last = centers[order[^1]];
        return string.Join(":",
            sourceUniqueId,
            along.X.ToString("G17", CultureInfo.InvariantCulture),
            along.Y.ToString("G17", CultureInfo.InvariantCulture),
            first.X.ToString("G17", CultureInfo.InvariantCulture),
            first.Y.ToString("G17", CultureInfo.InvariantCulture),
            last.X.ToString("G17", CultureInfo.InvariantCulture),
            last.Y.ToString("G17", CultureInfo.InvariantCulture),
            order.Count.ToString(CultureInfo.InvariantCulture));
    }
}

internal static class LabelRoomAlongProbe
{
    internal const int MaxAlongProbeMultiples = 5;

    // Центр самого сегмента или одного из двух его соседей по цепочке (order — порядок вдоль) в помещении.
    internal static bool RoomNearby(IReadOnlyList<bool> inRoomBySegment, IReadOnlyList<int> order, int sequence) =>
        inRoomBySegment[order[sequence]]
        || (sequence > 0 && inRoomBySegment[order[sequence - 1]])
        || (sequence + 1 < order.Count && inRoomBySegment[order[sequence + 1]]);

    // На одном кольце сначала Negative. maxFt не ниже stepFt — иначе цикл пуст.
    internal static (T? Home, AlongDirection Along) TryNearest<T>(
        LabelPoint center,
        LabelPoint along,
        double stepFt,
        double maxFt,
        Func<LabelPoint, T?> atPoint)
        where T : class
    {
        if (!(stepFt > 0))
        {
            return (null, AlongDirection.None);
        }

        maxFt = Math.Max(maxFt, stepFt);
        for (double dist = stepFt; dist <= maxFt + LabelLayoutConfig.GeometryTolerance; dist += stepFt)
        {
            T? negative = atPoint(center - (along * dist));
            if (negative is not null)
            {
                return (negative, AlongDirection.Negative);
            }

            T? positive = atPoint(center + (along * dist));
            if (positive is not null)
            {
                return (positive, AlongDirection.Positive);
            }
        }

        return (null, AlongDirection.None);
    }
}
