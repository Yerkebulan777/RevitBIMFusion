using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Tests;

internal static class LabelLayoutTestKit
{
    // Раскладка без препятствий.
    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelQuad> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }
}
