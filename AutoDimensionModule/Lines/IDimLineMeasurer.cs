using AutoDimensionModule.Selection;
using AutoDimensionModule.TextLayout;


namespace AutoDimensionModule.Lines;

/// <summary>What <see cref="DimLineContext"/> needs from the view: measure a line against its faces and pack its text. Revit adapter: <see cref="DimensionReferenceCounter"/>; test adapter: the stub in the tests project.</summary>
internal interface IDimLineMeasurer
{
    /// <summary>With <paramref name="faces"/> null the measurer collects the faces itself; otherwise the stored list is measured as given.</summary>
    public DimLine MeasureAndScoreLine(DimLine line, IReadOnlyList<DimLineMeasurement.Face>? faces = null);

    public PairTextPacking.Result EvaluateTextPacking(DimLine line);
}
