using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct LabelMetrics(double GlyphHeight, double GlyphWidth, double ProxyWidth, double ProxyHeight, double BottomOffset);

internal readonly record struct LabelShiftSteps(double Along, double RowPitch);

internal static class LabelLayoutConfig
{
    internal const double FontAspectRatio = 0.65;
    internal const double SampleCharCount = 3;

    internal const double HorizontalClearanceSheetMm = 0;
    internal const double VerticalClearanceSheetMm = 0.5;
    internal const double FitClearanceSheetMm = 0.5;
    internal const double AlongStepWidthFactor = 0.5;
    internal const double RowPitchHeightFactor = 1.5;
    internal const double OrderToleranceSheetMm = 0.1;

    internal const double GeometryToleranceFt = 1e-9;
    internal const double SpatialCellHeightFactor = 8;
    internal const double ApplyToleranceFt = 1e-4;

    internal static double SpatialCellSize(double labelHeight) => labelHeight * SpatialCellHeightFactor;

    internal const int MaxSearchSteps = 7;
    internal const int RaisedAlongSteps = 5;
    internal const int MaxCandidatesPerLabel = 96;
    internal const int ViewBudgetMs = 500;
    internal const long MaxPreparationChecks = 1_000_000;

    internal static double SheetMmToModelFt(double sheetMm, int viewScale) => UnitManager.MmToFoot(sheetMm * viewScale);

    internal static double InnerAlongStep(double proxyWidth) => proxyWidth * AlongStepWidthFactor;

    internal static double AlongOffset(int step, double width, double alongStep) =>
        step <= 0 ? 0 : width + ((step - 1) * alongStep);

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

    internal static LabelMetrics CreateMetrics(double glyphHeight, int viewScale)
    {
        if (viewScale <= 0 || !(glyphHeight > 0) || double.IsInfinity(glyphHeight))
        {
            throw new InvalidOperationException("Не читается TEXT_SIZE (или ≤ 0).");
        }

        double horizontalClearance = SheetMmToModelFt(HorizontalClearanceSheetMm, viewScale);
        double verticalClearance = SheetMmToModelFt(VerticalClearanceSheetMm, viewScale);
        double glyphWidth = glyphHeight * FontAspectRatio * SampleCharCount;
        return new LabelMetrics(glyphHeight, glyphWidth, glyphWidth + (2 * horizontalClearance), glyphHeight + (2 * verticalClearance), verticalClearance);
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
