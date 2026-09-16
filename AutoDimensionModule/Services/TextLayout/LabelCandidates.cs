using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelCandidates
{
    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, LabelRole role, bool pinned = false, LabelSearchRange? range = null)
    {
        if (pinned)
        {
            return [Default(label)];
        }

        LabelSearchRange search = range ?? LabelSearchRange.Standard;
        string textKey = TextKey(label);
        IReadOnlyList<LabelCandidate> built = role.Kind == LabelKind.TerminalShort ? Terminal(label, textKey, role.Escape, search) : Rows(label, textKey, role.Kind, search);
        return Ranked(built, search.CandidateCap);
    }

    internal static LabelCandidate Default(LayoutLabel label) => Default(label, TextKey(label));

    private static LabelCandidate Default(LayoutLabel label, string textKey) => Create(label, textKey, label.DefaultPosition, 0, false, 0, 0, 1, LabelKind.Fit);

    internal static double TerminalStep(LayoutLabel label) => LabelLayoutConfig.TerminalStep(label.Width, label.TerminalGap);

    internal static IReadOnlyList<LabelCandidate> Ranked(IReadOnlyList<LabelCandidate> candidates, int max)
    {
        var ordered = new List<LabelCandidate>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            ordered.Add(candidates[i]);
        }

        ordered.Sort(LabelGroupSolver.ComparePreference);
        return Cap(ordered, max);
    }

    private static List<LabelCandidate> Terminal(LayoutLabel label, string textKey, AlongEscape escape, LabelSearchRange range)
    {
        int sides = ((escape & AlongEscape.Negative) != 0 ? 1 : 0) + ((escape & AlongEscape.Positive) != 0 ? 1 : 0);
        var candidates = new List<LabelCandidate>(range.MaxTerminalSteps * (1 + range.MaxTerminalRows) * sides);
        double step = TerminalStep(label);
        double pitch = label.Pitch;
        for (int k = 1; k <= range.MaxTerminalSteps; k++)
        {
            AddTerminal(candidates, label, textKey, escape, -k * step, k * step, 0, 0, 0, k, 1);
        }

        for (int k = 1; k <= range.MaxTerminalSteps; k++)
        {
            for (int row = 1; row <= range.MaxTerminalRows; row++)
            {
                AddTerminal(candidates, label, textKey, escape, -k * step, k * step, 1, row, row * pitch, k, 1);
            }
        }

        return candidates;
    }

    private static void AddTerminal(
        List<LabelCandidate> candidates,
        LayoutLabel label,
        string textKey,
        AlongEscape escape,
        double negativeAlong,
        double positiveAlong,
        int phase,
        int row,
        double perpendicularShift,
        int step,
        int side)
    {
        if ((escape & AlongEscape.Negative) != 0)
        {
            candidates.Add(Shifted(label, textKey, negativeAlong, perpendicularShift, row, false, phase, step, side, LabelKind.TerminalShort));
        }

        if ((escape & AlongEscape.Positive) != 0)
        {
            candidates.Add(Shifted(label, textKey, positiveAlong, perpendicularShift, row, false, phase, step, side, LabelKind.TerminalShort));
        }
    }

    private static IReadOnlyList<LabelCandidate> Rows(LayoutLabel label, string textKey, LabelKind kind, LabelSearchRange range)
    {
        bool fits = kind == LabelKind.Fit;
        var candidates = new List<LabelCandidate>((2 * range.MaxRows * LabelLayoutConfig.AlongShiftVariants) + (fits ? 1 : 0));
        if (fits)
        {
            candidates.Add(Default(label, textKey));
        }

        AddSideRows(candidates, label, textKey, fits, 1, kind, range);
        AddSideRows(candidates, label, textKey, fits, -1, kind, range);
        return candidates;
    }

    private static void AddSideRows(List<LabelCandidate> candidates, LayoutLabel label, string textKey, bool fits, int side, LabelKind kind, LabelSearchRange range)
    {
        double step = label.AlongStep;
        double pitch = label.Pitch;
        for (int row = 1; row <= range.MaxRows; row++)
        {
            for (int shift = 0; shift < LabelLayoutConfig.AlongShiftVariants; shift++)
            {
                double along = shift == 0 ? 0 : shift == 1 ? -step : step;
                double perpendicular = row * pitch * side;
                candidates.Add(Shifted(label, textKey, along, perpendicular, row, fits, 1, shift, side, kind));
            }
        }
    }

    private static IReadOnlyList<LabelCandidate> Cap(IReadOnlyList<LabelCandidate> candidates, int max)
    {
        if (candidates.Count <= max)
        {
            return candidates;
        }

        var limited = new List<LabelCandidate>(max);
        for (int i = 0; i < max; i++)
        {
            limited.Add(candidates[i]);
        }

        return limited;
    }

    private static LabelCandidate Shifted(LayoutLabel label, string textKey, double alongShift, double perpendicularShift, int row, bool fits, int phase, int step, int side, LabelKind kind)
    {
        LabelPoint along = label.Along * alongShift;
        LabelPoint normal = label.Normal * perpendicularShift;
        LabelPoint position = label.DefaultPosition + along + normal;
        return Create(label, textKey, position, row, fits, phase, step, side, kind);
    }

    private static LabelCandidate Create(LayoutLabel label, string textKey, LabelPoint position, int row, bool fits, int phase, int step, int side, LabelKind kind)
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
        var quad = new LabelQuad(lowerLeft, lowerRight, topRight, topLeft);
        var leftNearer = (left - label.Origin).Length <= (right - label.Origin).Length;
        var elbow = leftNearer ? left : right;
        var end = leftNearer ? right : left;
        var displacement = position - label.DefaultPosition;
        var alongShift = displacement.Dot(label.Along);
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        int movedFit = fits && moved ? 1 : 0;
        string alongKey = alongShift.ToString("G17", CultureInfo.InvariantCulture);
        string candidateKey = $"{side}:{phase}:{row}:{step}:{alongKey}";
        double alongCoordinate = position.Dot(label.Along);
        double alongStep = kind == LabelKind.TerminalShort ? TerminalStep(label) : label.AlongStep;
        double distance = LabelLayoutConfig.DistanceFromDefault(alongShift, offset, alongStep, label.Pitch);
        return new LabelCandidate(position, box, label.Origin, elbow, end, moved, offset, movedFit, alongShift, row, label.ChainId, label.Sequence, alongCoordinate, phase, step, side, kind, textKey, candidateKey, quad, label.OrderTolerance, DistanceFromDefault: distance);
    }

    internal static string TextKey(LayoutLabel label)
    {
        string sequence = label.Sequence.ToString(CultureInfo.InvariantCulture);
        if (label.ChainKey.Length > 0)
        {
            return label.ChainKey + ":" + sequence;
        }

        return string.Join(":",
            label.Origin.X.ToString("G17", CultureInfo.InvariantCulture),
            label.Origin.Y.ToString("G17", CultureInfo.InvariantCulture),
            label.Along.X.ToString("G17", CultureInfo.InvariantCulture),
            label.Along.Y.ToString("G17", CultureInfo.InvariantCulture),
            sequence);
    }
}
