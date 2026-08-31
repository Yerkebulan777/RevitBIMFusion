namespace AutoDimensionModule.Services;

internal sealed class TextLayoutEngine
{
    private readonly TextLayoutContext _ctx;

    internal TextLayoutEngine(TextLayoutInput input)
    {
        _ctx = new TextLayoutContext(input);
        TextLayoutClassify.Apply(_ctx);
    }

    internal static IReadOnlyList<TextLayoutDecision> Run(TextLayoutInput input) =>
        new TextLayoutEngine(input).Run();

    internal IReadOnlyList<TextLayoutDecision> Run()
    {
        if (_ctx.Segments.Count == 0)
        {
            return [];
        }

        TextLayoutFit.ApplyAll(_ctx);
        TextLayoutTerminals.Apply(_ctx);
        TextLayoutLadder.Apply(_ctx);
        return _ctx.Results();
    }

    // Test seam: FIT only, optional segment order.
    internal IReadOnlyList<TextLayoutDecision> FitOnLine(IReadOnlyList<int> segmentOrder) =>
        TextLayoutFit.ApplyOrder(_ctx, segmentOrder);
}
