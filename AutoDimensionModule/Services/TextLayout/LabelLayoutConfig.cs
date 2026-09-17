using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct LabelMetrics(double GlyphHeight, double GlyphWidth, double ProxyWidth, double ProxyHeight, double BottomOffset);

internal readonly record struct LabelShiftSteps(double TerminalAlong, double InnerAlong, double RowPitch);

internal static class LabelLayoutConfig
{
    internal const double FontAspectRatio = 0.75;
    internal const double SampleCharCount = 3.5;

    internal const double HorizontalClearanceSheetMm = 1.0;
    internal const double VerticalClearanceSheetMm = 1.0;
    internal const double FitClearanceSheetMm = 0.5;
    internal const double AlongStepWidthFactor = 0.5;
    internal const double RowPitchHeightFactor = 1.5;
    internal const double OrderToleranceSheetMm = 0.1;

    internal const double GeometryToleranceFt = 1e-9;
    internal const double ApplyToleranceFt = 1e-4;

    internal const int TerminalPhaseASteps = 5;
    internal const int PreferredRows = 3;
    internal const int ReserveRows = 6;
    internal const int RecoveryRows = 9;
    internal const int RecoveryWideRows = 12;
    internal const int RecoveryTerminalRows = 6;
    internal const int RecoveryWideTerminalRows = 9;
    internal const int RecoveryTerminalSteps = 8;
    internal const int RecoveryWideTerminalSteps = 12;
    internal const int AlongShiftVariants = 3;

    internal const int InitialCandidates = 16;
    internal const int ExpandedCandidates = 48;
    internal const int RecoveryCandidates = 72;
    internal const int MaxCandidatesPerLabel = 96;
    internal const int RecoveryWideCandidates = MaxCandidatesPerLabel;
    internal const int SmallGroupSize = 24;
    internal const int ComponentBudgetMs = 30;
    internal const int ViewBudgetMs = 500;
    internal const long NodeLimit = 100_000;
    internal const long MaxPreparationChecks = 1_000_000;

    internal static double SheetMmToModelFt(double sheetMm, int viewScale) => UnitManager.MmToFoot(sheetMm * viewScale);

    internal static double TerminalStep(double proxyWidth, double terminalGap) => (proxyWidth * AlongStepWidthFactor) + terminalGap;

    internal static double RowPitch(double proxyHeight, double rowGap) => proxyHeight + rowGap;

    internal static double InnerAlongStep(double proxyWidth) => proxyWidth * AlongStepWidthFactor;

    internal static LabelShiftSteps CreateShiftSteps(double proxyWidth, double proxyHeight)
    {
        double along = InnerAlongStep(proxyWidth);
        double rowGap = proxyHeight * (RowPitchHeightFactor - 1);
        double rowPitch = RowPitch(proxyHeight, rowGap);
        return new LabelShiftSteps(along, along, rowPitch);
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

internal readonly record struct LabelSearchRange(string Name, int MaxRows, int MaxTerminalRows, int MaxTerminalSteps, int MaxCandidates)
{
    internal int CandidateCap => Math.Min(MaxCandidates, LabelLayoutConfig.MaxCandidatesPerLabel);

    internal static LabelSearchRange Standard { get; } = new(
        "Standard",
        LabelLayoutConfig.ReserveRows,
        LabelLayoutConfig.PreferredRows,
        LabelLayoutConfig.TerminalPhaseASteps,
        LabelLayoutConfig.ExpandedCandidates);

    internal static LabelSearchRange Recovery { get; } = new(
        "Recovery",
        LabelLayoutConfig.RecoveryRows,
        LabelLayoutConfig.RecoveryTerminalRows,
        LabelLayoutConfig.RecoveryTerminalSteps,
        LabelLayoutConfig.RecoveryCandidates);

    internal static LabelSearchRange Wide { get; } = new(
        "Wide",
        LabelLayoutConfig.RecoveryWideRows,
        LabelLayoutConfig.RecoveryWideTerminalRows,
        LabelLayoutConfig.RecoveryWideTerminalSteps,
        LabelLayoutConfig.MaxCandidatesPerLabel);

    internal static IReadOnlyList<LabelSearchRange> Stages { get; } = [Standard, Recovery, Wide];
}
