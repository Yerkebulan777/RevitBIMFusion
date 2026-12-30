using System.Globalization;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;

namespace AutoDimensionModule.TextLayout;

internal readonly record struct LabelMetrics(double Height, double Width, double BottomPad = 0)
{
    internal double GlyphLift { get; init; }
    internal double TextToLineDistance { get; init; }
    internal double TopPad { get; init; }

    internal LabelMetrics AnchoredAtLine(double textToLineDistance)
        => this with { GlyphLift = Math.Max(GlyphLift, Math.Max(0, textToLineDistance)) };
}


internal readonly record struct VisibleText(int CharCount, bool Overridden)
{
    internal bool IsEmpty => CharCount == 0;
}

internal static class LabelLayoutConfig
{
    internal const double FontAspectRatio = 0.65;
    internal const double SampleCharCount = 3;

    internal const double GlyphLiftHeightFactor = 0.3;
    internal const double FirstRowHeightFactor = 1.25;
    internal const double AlongPitchHeightFactor = 0.5;
    internal const double SegmentEndGapHeightFactor = 0.5;
    internal const double SegmentEndSlidePrecisionHeightFactor = 0.1;
    internal const double RowPitchHeightFactor = 1.5;

    internal const double DimensionLineHalfThicknessMm = 1.0;

    internal const double ReferenceTopPadFactor = 0.05;
    internal const double ReferenceBottomPadFactor = 0.15;

    internal const double GeometryTolerance = 1e-9;
    internal const double SpatialCellHeightFactor = 8;
    internal const double ApplyTolerance = 1e-4;

    internal static double SameValueTolerance => UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
    internal const double FitNearAlongEndGapMm = 50.0;
    internal const double FitMidAlongEndGapMm = 100.0;
    internal const double FitFarAlongEndGapMm = 150.0;
    internal const int FitNearAlongSteps = 5;
    internal const int FitMidAlongSteps = 7;
    internal const int FitMaxAlongSteps = 9;
    internal const int ChainEndMaxAlongSteps = 7;
    internal const int NeighborFitAlongSteps = 3;
    internal const int BandAlongSteps = 3;
    internal const int FarRowMaxAlongSteps = 3;

    internal const double StackAlongMaxHeightFactor = 3.0;
    internal static double StackMaxAlongDistance(double height) => StackAlongMaxHeightFactor * height;

    internal static double CalculateFitSegmentEndGap(int step)
    {
        double gapMm = step <= FitNearAlongSteps ? FitNearAlongEndGapMm
            : step <= FitMidAlongSteps ? FitMidAlongEndGapMm
            : FitFarAlongEndGapMm;
        return UnitManager.MmToFoot(gapMm);
    }

    internal static bool IsLineNeighbor(double length) => Math.Round(UnitManager.FootToMm(length)) >= DimensionThresholds.TextLineMinNeighborLengthMm;

    internal static double CalculateSpatialCellSize(double labelHeight) => labelHeight * SpatialCellHeightFactor;

    internal const int MaxAlongSteps = 5;
    internal const int MaxRows = 5;
    internal const int TwoSidedRows = 3;

    // С этого ряда подпись считается уехавшей далеко: после расстановки ей ищется место ближе.
    internal const int FarRow = 3;
    internal const double PullStepHeightFactor = 0.1;

    internal static double CalculateDefaultAlongPitch(double proxyHeight) => proxyHeight * AlongPitchHeightFactor;

    // Обратная сторона линии нежелательна: выше TwoSidedRows подпись поднимается только на своей.
    internal static int MaxRowOn(int side) => side < 0 ? TwoSidedRows : MaxRows;

    // Шаг 1 = ширина эталона W, дальше +alongPitch.
    internal static double CalculateAlongOffset(int step, double width, double alongPitch) =>
        step <= 0 ? 0 : width + ((step - 1) * alongPitch);

    internal static double CalculateRowOffset(int row, double height, double rowPitch) =>
        row <= 0 ? 0 : (height * FirstRowHeightFactor) + ((row - 1) * rowPitch);

    internal static double CalculateDefaultRowPitch(double proxyHeight) => proxyHeight * RowPitchHeightFactor;

    internal static VisibleText ReadVisibleText(string? valueString, string? prefix, string? suffix, string? valueOverride)
    {
        bool overridden = valueOverride is { Length: > 0 };
        int value = overridden ? valueOverride!.Length : valueString?.Length ?? 0;
        return value == 0 ? default : new VisibleText(value + (prefix?.Length ?? 0) + (suffix?.Length ?? 0), overridden);
    }

    internal static double CalculateSampleCharacterCount(VisibleText text) =>
        text.Overridden ? text.CharCount : Math.Min(Math.Max(text.CharCount, 2), 5);

    internal static double CalculateReferenceWidth(double sampleWidth, VisibleText text) =>
        sampleWidth * CalculateSampleCharacterCount(text) / SampleCharCount;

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

        double top = glyphHeight * ReferenceTopPadFactor;
        double bottom = (glyphHeight * ReferenceBottomPadFactor) + Math.Max(0, typeOffset);
        return new LabelMetrics(glyphHeight + top + bottom, glyphHeight * FontAspectRatio * SampleCharCount * widthFactor, bottom) { TopPad = top, TextToLineDistance = Math.Max(0, typeOffset) };
    }

}
