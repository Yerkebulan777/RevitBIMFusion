using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Механика вида: коллектор линейных Dimension → disposition → Delete batch.
// Правила и Facts — ExistingLinearDimensionPolicy (Decide / CollectLockedOutlines).
internal static class ExistingLinearDimensionCleaner
{
    internal static List<TextOutline> Apply(View view, TextOutlineSizing sizing, double cutZ)
    {
        var lockedOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        foreach (Dimension dimension in new FilteredElementCollector(view.Document, view.Id)
                     .OfClass(typeof(Dimension))
                     .Cast<Dimension>())
        {
            ExistingLinearDimensionDisposition disposition = ExistingLinearDimensionPolicy.Decide(
                ExistingLinearDimensionPolicy.ReadFacts(dimension));
            if (disposition == ExistingLinearDimensionDisposition.CollectOutlines)
            {
                ExistingLinearDimensionPolicy.CollectLockedOutlines(dimension, sizing, lockedOutlines, cutZ);
                continue;
            }

            if (disposition == ExistingLinearDimensionDisposition.Delete)
            {
                deleteIds.Add(dimension.Id);
            }
        }

        if (deleteIds.Count > 0)
        {
            _ = view.Document.Delete(deleteIds);
        }

        return lockedOutlines;
    }
}
