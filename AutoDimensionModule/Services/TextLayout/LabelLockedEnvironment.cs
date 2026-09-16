namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelLockedEnvironment
{
    internal static List<LabelBox> FromKeptTexts(
        IReadOnlyList<LabelBox> textBoxes,
        IReadOnlyList<(LabelPoint Origin, LabelPoint Elbow, LabelPoint End)>? leaders)
    {
        var boxes = new List<LabelBox>(textBoxes);
        if (leaders == null)
        {
            return boxes;
        }

        for (int i = 0; i < leaders.Count; i++)
        {
            (LabelPoint origin, LabelPoint elbow, LabelPoint end) = leaders[i];
            boxes.Add(LabelBox.Between(origin, elbow).Union(LabelBox.Between(elbow, end)));
        }

        return boxes;
    }
}
