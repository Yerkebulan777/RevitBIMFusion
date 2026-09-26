using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct LabelMetrics(double Height, double Width, double BottomOffset = 0);

// Pitch — расстояние между соседними местами текста: вдоль линии (Along) и между рядами (Row). Step — номер шага.
internal readonly record struct LabelPitches(double Along, double Row);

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

    // WHY: TEXT_DIST_TO_LINE уже в TextPosition; в TextOffset не складывать.
    internal const double TextLineGapHeightFactor = 0.3;
    internal const double AlongPitchWidthFactor = 0.5;
    internal const double RowPitchHeightFactor = 1.5;

    // WHY: рамка 1,1×TEXT_SIZE, сдвиг вниз на 0,05×TEXT_SIZE — запас по 0,05 сверху и снизу глифа.
    internal const double ReferencePadFactor = 0.05;
    internal const double ReferenceHeightFactor = 1 + (2 * ReferencePadFactor);

    internal const double GeometryToleranceFt = 1e-9;
    internal const double SpatialCellHeightFactor = 8;
    internal const double ApplyToleranceFt = 1e-4;

    internal static double SpatialCellSize(double labelHeight) => labelHeight * SpatialCellHeightFactor;

    internal const int MaxSearchSteps = 7;
    internal const int RaisedAlongSteps = 5;
    internal const int MaxCandidatesPerLabel = 96;

    internal static double SheetMmToModelFt(double sheetMm, int viewScale) => UnitManager.MmToFoot(sheetMm * viewScale);

    internal static double DefaultAlongPitch(double proxyWidth) => proxyWidth * AlongPitchWidthFactor;

    internal static double AlongOffset(int step, double width, double alongPitch) =>
        step <= 0 ? 0 : width + ((step - 1) * alongPitch);

    internal static double RowOffset(int row, double rowPitch) =>
        row <= 0 ? 0 : row * rowPitch;

    internal static double DefaultRowPitch(double proxyHeight) => proxyHeight * RowPitchHeightFactor;

    internal static LabelPitches CreatePitches(double proxyWidth, double proxyHeight) =>
        new(DefaultAlongPitch(proxyWidth), DefaultRowPitch(proxyHeight));

    internal static double DistanceFromDefault(double alongShift, double perpendicularShift, double alongPitch, double rowPitch)
    {
        double alongNorm = alongPitch > GeometryToleranceFt ? Math.Abs(alongShift) / alongPitch : 0;
        double perpNorm = rowPitch > GeometryToleranceFt ? Math.Abs(perpendicularShift) / rowPitch : 0;
        return Math.Max(alongNorm, perpNorm);
    }

    // WHY: префикс, суффикс и ValueOverride — только если заданы (не пустые); ValueOverride заменяет значение. Пустое значение — 0 (эталона нет).
    internal static VisibleText ReadVisibleText(string? valueString, string? prefix, string? suffix, string? valueOverride)
    {
        bool overridden = valueOverride is { Length: > 0 };
        int value = overridden ? valueOverride!.Length : valueString?.Length ?? 0;
        return value == 0 ? default : new VisibleText(value + (prefix?.Length ?? 0) + (suffix?.Length ?? 0), overridden);
    }

    // WHY: ValueOverride — эталон по точной длине текста; иначе от 2 («50») до 5 («12000») символов, длиннее — 5. Пустой текст сюда не доходит.
    internal static double SampleChars(VisibleText text) =>
        text.Overridden ? text.CharCount : Math.Min(Math.Max(text.CharCount, 2), 5);

    // WHY: ширина N символов плюс запас pad (= 0,05×TEXT_SIZE, как сверху и снизу) спереди и сзади; рамка стоит по середине W.
    internal static double ReferenceWidth(double sampleWidth, VisibleText text, double pad) =>
        (sampleWidth * SampleChars(text) / SampleCharCount) + (2 * pad);

    internal static LabelMetrics CreateMetrics(double glyphHeight, double widthFactor = 1)
    {
        if (!(glyphHeight > 0) || double.IsInfinity(glyphHeight))
        {
            throw new InvalidOperationException("Не читается TEXT_SIZE (или ≤ 0).");
        }

        if (!(widthFactor > 0) || double.IsInfinity(widthFactor))
        {
            throw new InvalidOperationException("Не читается TEXT_WIDTH_SCALE (или ≤ 0).");
        }

        double pad = glyphHeight * ReferencePadFactor;
        return new LabelMetrics(glyphHeight + (2 * pad), glyphHeight * FontAspectRatio * SampleCharCount * widthFactor, pad);
    }
}
