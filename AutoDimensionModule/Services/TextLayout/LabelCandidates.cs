namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelCandidates
{
    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, LabelRole role, bool pinned = false)
    {
        if (pinned)
        {
            return [Default(label)];
        }

        return role.Kind == LabelKind.TerminalShort ? Terminal(label, role.Escape) : Rows(label, includeStaff: role.Kind == LabelKind.Fit);
    }

    internal static LabelCandidate Default(LayoutLabel label) => Create(label, label.DefaultPosition, 0, false, 0, 0);

    internal static double TerminalStep(LayoutLabel label) => LabelLayoutConfig.TerminalStep(label.Width, label.TerminalGap);

    private static List<LabelCandidate> Terminal(LayoutLabel label, AlongEscape escape)
    {
        var candidates = new List<LabelCandidate>();
        double step = TerminalStep(label);
        AddAlongPhase(candidates, label, escape, step, phase: 0, row: 0, perpendicularShift: 0);
        for (int row = 1; row <= LabelLayoutConfig.PreferredRows; row++)
        {
            AddAlongPhase(candidates, label, escape, step, 1, row, row * label.Height * 1.8);
        }

        return candidates;
    }

    private static void AddAlongPhase(List<LabelCandidate> candidates, LayoutLabel label, AlongEscape escape, double step, int phase, int row, double perpendicularShift)
    {
        int startK = phase == 0 ? 1 : 0;
        for (int k = startK; k <= LabelLayoutConfig.TerminalPhaseASteps; k++)
        {
            if (k == 0)
            {
                candidates.Add(Shifted(label, 0, perpendicularShift, row, false, phase, 0, 1));
                continue;
            }

            if ((escape & AlongEscape.Negative) != 0)
            {
                candidates.Add(Shifted(label, -k * step, perpendicularShift, row, false, phase, k, 1));
            }

            if ((escape & AlongEscape.Positive) != 0)
            {
                candidates.Add(Shifted(label, k * step, perpendicularShift, row, false, phase, k, 1));
            }
        }
    }

    private static IReadOnlyList<LabelCandidate> Rows(LayoutLabel label, bool includeStaff)
    {
        var candidates = new List<LabelCandidate>(LabelLayoutConfig.ExpandedCandidates);
        if (includeStaff)
        {
            candidates.Add(Default(label));
        }

        AddSideRows(candidates, label, includeStaff, side: 1);
        AddSideRows(candidates, label, includeStaff, side: -1);
        return candidates;
    }

    private static void AddSideRows(List<LabelCandidate> candidates, LayoutLabel label, bool fits, int side)
    {
        double step = label.Width + (label.Height * 0.4);
        for (int row = 1; row <= LabelLayoutConfig.ReserveRows && candidates.Count < LabelLayoutConfig.ExpandedCandidates; row++)
        {
            for (int shift = 0; shift < LabelLayoutConfig.AlongShiftVariants && candidates.Count < LabelLayoutConfig.ExpandedCandidates; shift++)
            {
                double along = shift == 0 ? 0 : shift == 1 ? -step : step;
                double perpendicular = row * label.Height * 1.8 * side;
                candidates.Add(Shifted(label, along, perpendicular, row, fits, 1, shift, side));
            }
        }
    }

    private static LabelCandidate Shifted(LayoutLabel label, double alongShift, double perpendicularShift, int row, bool fits, int phase, int step, int side)
    {
        LabelPoint position = label.DefaultPosition + (label.Along * alongShift) + (label.Normal * perpendicularShift);
        return Create(label, position, row, fits, phase, step, side);
    }

    private static LabelCandidate Create(LayoutLabel label, LabelPoint position, int row, bool fits, int phase, int step, int side = 1)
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
        var box = bottom.Union(top);
        var leftNearer = (left - label.Origin).Length <= (right - label.Origin).Length;
        var elbow = leftNearer ? left : right;
        var end = leftNearer ? right : left;
        var displacement = position - label.DefaultPosition;
        var alongShift = displacement.Dot(label.Along);
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        int movedFit = fits && moved ? 1 : 0;
        return new LabelCandidate(position, box, label.Origin, elbow, end, moved, offset, movedFit, alongShift, row, label.ChainId, label.Sequence, position.Dot(label.Along), phase, step, side);
    }
}
