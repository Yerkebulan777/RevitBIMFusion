using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;

namespace AutoDimensionModule.Pipeline;

/// <summary>
/// Mutable state of one dimensioning run. Pipeline phases read and write named fields instead of captured locals
/// and stop by setting <see cref="Outcome"/>. Transaction boundaries and Revit reads stay in the coordinator phases.
/// </summary>
internal sealed class DimensionRunState(ViewPlan view, DimensionAlgorithmSettings algorithm, PlanViewRun run, bool? replaceForeignDimensions)
{
    internal RunOutcome Outcome { get; set; } = RunOutcome.Proceed;

    internal bool Stopped => Outcome != RunOutcome.Proceed;

    /// <summary>Rollback message of the run; pre-filled with the generic view-rollback text the group restores on failure.</summary>
    internal string Failure { get; set; } = "Не удалось сохранить размеры. Изменения вида отменены.";

    internal ViewPlan View { get; } = view;

    internal Document Doc { get; } = view.Document;

    internal DimensionAlgorithmSettings Algorithm { get; } = algorithm;

    internal PlanViewRun Run { get; } = run;

    internal bool? ReplaceForeignDimensions { get; } = replaceForeignDimensions;

    // Run inputs, set by the pre-group phases in order.
    internal DimensionReferencePairs? ExistingPairs { get; set; }
    internal int ExistingCount { get; set; }
    internal WallStubMerge.Plan WallMerge { get; set; } = null!;
    internal PlanHostSnapshot? Hosts { get; set; }
    internal List<PlanWallAxes.Axis> ThickWalls { get; set; } = null!;
    internal TraceIds TraceIds { get; set; } = null!;
    internal List<DimLine> PerimeterLines { get; set; } = null!;

    // Group-scoped state, set by the group phases in order.
    internal List<TextOutline> LockedOutlines { get; set; } = null!;
    internal FaceTable FaceTable { get; set; } = null!;
    internal List<PlanWallAxes.Axis> DimensionAxes { get; set; } = null!;
    internal List<LabelQuad> ExistingLines { get; set; } = null!;
    internal DimensionTextLayoutSession Session { get; set; } = null!;
    internal IReadOnlyDictionary<long, string> GridNotes { get; set; } = null!;
    internal IReadOnlyList<PlanWallAxes.Axis> Clearance { get; set; } = null!;
    internal DimLineContext Scoring { get; set; } = null!;
    internal DimensionRunContext PlacementContext { get; set; } = null!;
    internal RunLines Lines { get; set; } = null!;
    internal DimensionPlan.Result? LinePlacement { get; set; }
    internal PlanVerification.Forecast? PlanForecast { get; set; }
    internal PlanVerification.Creation? CreationCheck { get; set; }
    internal DimensionCategoryVisibility? CategoryVisibility { get; set; }
    internal LabelLayoutResult Solved { get; set; } = null!;
    internal ConflictReport FactConflicts { get; set; } = null!;
    internal LabelViewApplyResult TextResult { get; set; } = LabelApply.SummarizeResults([], abortTransaction: false);
    internal int TextContourLineCount { get; set; }
    internal ChainFact[] PlacementExpected { get; set; } = [];
    internal bool DimensionsComplete { get; set; } = true;
    internal int CreatedDimensions { get; set; }
    internal bool TextCaptured { get; set; }
    internal DimensionResult? CompletedResult { get; set; }
    internal int SkippedExisting { get; set; }

    internal void Stop(RunOutcome outcome) => Outcome = outcome;

    internal void Fail(string failure)
    {
        Failure = failure;
        Outcome = RunOutcome.Failure;
    }
}
