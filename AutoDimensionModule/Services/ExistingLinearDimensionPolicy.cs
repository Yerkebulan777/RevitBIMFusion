namespace AutoDimensionModule.Services;

internal enum ExistingLinearDimensionDisposition
{
    Ignore,
    Keep,
    CollectOutlines,
    Delete,
}

internal readonly record struct ExistingLinearDimensionFacts(
    bool Linear,
    bool Locked,
    int GridReferences,
    int OtherReferences,
    bool Grouped);

// Disposition: Decide (чистый) + ReadFacts/outlines в Policy.Revit. Cleaner — только Delete.
internal static partial class ExistingLinearDimensionPolicy
{
    internal static ExistingLinearDimensionDisposition Decide(ExistingLinearDimensionFacts facts)
    {
        if (!facts.Linear)
        {
            return ExistingLinearDimensionDisposition.Ignore;
        }

        if (facts.Locked)
        {
            return ExistingLinearDimensionDisposition.CollectOutlines;
        }

        if (facts.GridReferences > 0 && facts.GridReferences >= facts.OtherReferences)
        {
            return ExistingLinearDimensionDisposition.Keep;
        }

        // WHY: Delete члена группы рвёт TX — оставляем, Outline не собираем.
        return facts.Grouped
            ? ExistingLinearDimensionDisposition.Keep
            : ExistingLinearDimensionDisposition.Delete;
    }
}
