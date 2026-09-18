using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct LabelMetrics(double Height, double Width);

internal readonly record struct LabelShiftSteps(double Along, double RowPitch);

internal static class LabelLayoutConfig
{
    internal const double FontAspectRatio = 0.65;
    internal const double SampleCharCount = 3;

    // WHY: справка Revit — snap > Text Offset + 1,5×Text Size = зазор до текста + высота → зазор = Offset + 0,5×H.
    internal const double TextLineGapHeightFactor = 0.5;
    internal const double AlongStepWidthFactor = 0.5;
    internal const double RowPitchHeightFactor = 1.5;

    internal const double GeometryToleranceFt = 1e-9;
    internal const double SpatialCellHeightFactor = 8;
    internal const double ApplyToleranceFt = 1e-4;

    internal static double SpatialCellSize(double labelHeight) => labelHeight * SpatialCellHeightFactor;

    internal const int MaxSearchSteps = 7;
    internal const int RaisedAlongSteps = 5;
    internal const int MaxCandidatesPerLabel = 96;

    internal static double SheetMmToModelFt(double sheetMm, int viewScale) => UnitManager.MmToFoot(sheetMm * viewScale);

    internal static double InnerAlongStep(double proxyWidth) => proxyWidth * AlongStepWidthFactor;

    internal static double AlongOffset(int step, double width, double alongStep) =>
        step <= 0 ? 0 : width + ((step - 1) * alongStep);

    internal static double PerpOffset(int row, double height, double rowPitch) =>
        row <= 0 ? 0 : height + ((row - 1) * rowPitch);

    internal static double RowPitch(double proxyHeight, double rowGap) => proxyHeight + rowGap;

    internal static LabelShiftSteps CreateShiftSteps(double proxyWidth, double proxyHeight)
    {
        double along = InnerAlongStep(proxyWidth);
        double rowGap = proxyHeight * (RowPitchHeightFactor - 1);
        return new LabelShiftSteps(along, RowPitch(proxyHeight, rowGap));
    }

    internal static double DistanceFromDefault(double alongShift, double perpendicularShift, double alongStep, double rowPitch)
    {
        double alongNorm = alongStep > GeometryToleranceFt ? Math.Abs(alongShift) / alongStep : 0;
        double perpNorm = rowPitch > GeometryToleranceFt ? Math.Abs(perpendicularShift) / rowPitch : 0;
        return Math.Max(alongNorm, perpNorm);
    }

    internal static double GlyphBottomFromDragPoint(double textDistToLine, double glyphHeight) =>
        textDistToLine + (glyphHeight * TextLineGapHeightFactor);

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

        return new LabelMetrics(glyphHeight, glyphHeight * FontAspectRatio * SampleCharCount * widthFactor);
    }
}

internal readonly record struct LabelSearchRange(int MaxRows, int MaxTerminalRows, int MaxTerminalSteps, int MaxCandidates)
{
    internal int CandidateCap => Math.Min(MaxCandidates, LabelLayoutConfig.MaxCandidatesPerLabel);

    internal static LabelSearchRange All { get; } = new(
        LabelLayoutConfig.MaxSearchSteps,
        LabelLayoutConfig.MaxSearchSteps,
        LabelLayoutConfig.MaxSearchSteps,
        LabelLayoutConfig.MaxCandidatesPerLabel);
}
