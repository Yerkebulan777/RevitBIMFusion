namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelCandidates
{
    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, double alongShift, int maxCandidates)
    {
        var candidates = new List<LabelCandidate>(maxCandidates);
        var fits = label.Length >= label.Width + (label.Height * 0.3);
        if (fits)
        {
            candidates.Add(Default(label));
        }

        var step = label.Width + (label.Height * 0.4);
        for (var row = 1; candidates.Count < maxCandidates; row++)
        {
            for (var side = 1; side >= -1; side -= 2)
            {
                for (var shift = 0; shift < 3 && candidates.Count < maxCandidates; shift++)
                {
                    var delta = shift == 0 ? 0 : (shift == 1 ? -step : step);
                    var along = alongShift + delta;
                    var offset = row * label.Height * 1.8 * side;
                    var up = new LabelPoint(-label.Along.Y, label.Along.X);
                    var center = label.Origin + (label.Normal * offset) + (label.Along * along);
                    var position = center + (up * (label.BottomOffset - (label.Height * 0.5)));
                    var candidate = Create(label, position, row, fits);
                    candidates.Add(candidate);
                }
            }
        }

        return candidates;
    }

    internal static LabelCandidate Default(LayoutLabel label) => Create(label, label.DefaultPosition, 0, false);
    private static LabelCandidate Create(LayoutLabel label, LabelPoint position, int row, bool fits)
    {
        var up = new LabelPoint(-label.Along.Y, label.Along.X);
        var halfWidth = label.Along * (label.Width * 0.5);
        var left = position - halfWidth;
        var right = position + halfWidth;
        var lowerLeft = left - (up * label.BottomOffset);
        var lowerRight = right - (up * label.BottomOffset);
        var topLeft = lowerLeft + (up * label.Height);
        var topRight = lowerRight + (up * label.Height);
        var bottom = LabelBox.Between(lowerLeft, lowerRight);
        var top = LabelBox.Between(topLeft, topRight);
        var box = bottom.Union(top).Expand(label.Height * 0.15);
        var leftNearer = (left - label.Origin).Length <= (right - label.Origin).Length;
        var elbow = leftNearer ? left : right;
        var end = leftNearer ? right : left;
        var displacement = position - label.DefaultPosition;
        var offset = Math.Abs(displacement.Dot(label.Normal));
        var movedFit = fits && row != 0 ? 1 : 0;
        var alongShift = Math.Abs(displacement.Dot(label.Along));
        return new LabelCandidate(position, box, label.Origin, elbow, end, row != 0, offset, movedFit, alongShift, row);
    }
}