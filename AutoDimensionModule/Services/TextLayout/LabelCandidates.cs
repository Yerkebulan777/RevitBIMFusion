using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelCandidates
{
    private readonly record struct Slot(double AlongShift, double PerpendicularShift, int Row, bool Fits, int Phase, int Step, int Side, LabelKind Kind);

    private readonly record struct SlotScore(int OppositeSide, int PhaseB, int MovedFit, double Distance, double LeaderLength, double AlongShift, string CandidateKey) : IComparable<SlotScore>
    {
        public int CompareTo(SlotScore other)
        {
            int order = LabelGroupSolver.ComparePreferencePrefix(
                (OppositeSide, PhaseB, MovedFit, Distance, Distance, LeaderLength, AlongShift),
                (other.OppositeSide, other.PhaseB, other.MovedFit, other.Distance, other.Distance, other.LeaderLength, other.AlongShift));
            return order != 0 ? order : string.CompareOrdinal(CandidateKey, other.CandidateKey);
        }
    }

    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, LabelRole role, bool pinned = false, LabelSearchRange? range = null, Dictionary<string, LabelCandidate>? created = null)
    {
        if (pinned)
        {
            if (created != null && created.TryGetValue(Key(1, 0, 0, 0, 0), out LabelCandidate? cached))
            {
                return [cached];
            }

            LabelCandidate staff = Default(label);
            created?.Add(staff.CandidateKey, staff);
            return [staff];
        }

        LabelSearchRange search = range ?? LabelSearchRange.Standard;
        var slots = new List<Slot>(Capacity(role.Kind, search, role.Escape));
        Collect(slots, role, search);
        string textKey = TextKey(label);
        if (slots.Count <= search.CandidateCap)
        {
            return Ranked(MaterializeAll(label, textKey, slots, created), search.CandidateCap);
        }

        return MaterializeTop(label, textKey, slots, search.CandidateCap, created);
    }

    internal static IReadOnlyList<LabelCandidate> Unranked(LayoutLabel label, LabelRole role, LabelSearchRange range)
    {
        var slots = new List<Slot>(Capacity(role.Kind, range, role.Escape));
        Collect(slots, role, range);
        return MaterializeAll(label, TextKey(label), slots, created: null);
    }

    internal static LabelCandidate Default(LayoutLabel label) => Default(label, TextKey(label));

    private static LabelCandidate Default(LayoutLabel label, string textKey) => Create(label, textKey, label.DefaultPosition, 0, false, 0, 0, 1, LabelKind.Fit);

    internal static double TerminalStep(LayoutLabel label) => LabelLayoutConfig.TerminalStep(label.Width, label.TerminalGap);

    internal static IReadOnlyList<LabelCandidate> Ranked(IReadOnlyList<LabelCandidate> candidates, int max)
    {
        var ordered = new List<LabelCandidate>(candidates);
        ordered.Sort(LabelGroupSolver.ComparePreference);
        if (ordered.Count > max)
        {
            ordered.RemoveRange(max, ordered.Count - max);
        }

        return ordered;
    }

    private static int Capacity(LabelKind kind, LabelSearchRange range, AlongEscape escape)
    {
        if (kind == LabelKind.TerminalShort)
        {
            int sides = ((escape & AlongEscape.Negative) != 0 ? 1 : 0) + ((escape & AlongEscape.Positive) != 0 ? 1 : 0);
            return range.MaxTerminalSteps * (1 + range.MaxTerminalRows) * sides;
        }

        return (2 * range.MaxRows * LabelLayoutConfig.AlongShiftVariants) + (kind == LabelKind.Fit ? 1 : 0);
    }

    private static void Collect(List<Slot> slots, LabelRole role, LabelSearchRange range)
    {
        if (role.Kind == LabelKind.TerminalShort)
        {
            CollectTerminal(slots, role.Escape, range);
            return;
        }

        CollectRows(slots, role.Kind, range);
    }

    private static void CollectTerminal(List<Slot> slots, AlongEscape escape, LabelSearchRange range)
    {
        for (int k = 1; k <= range.MaxTerminalSteps; k++)
        {
            AddTerminal(slots, escape, 0, 0, 0, k);
        }

        for (int k = 1; k <= range.MaxTerminalSteps; k++)
        {
            for (int row = 1; row <= range.MaxTerminalRows; row++)
            {
                AddTerminal(slots, escape, 1, row, row, k);
            }
        }
    }

    private static void AddTerminal(List<Slot> slots, AlongEscape escape, int phase, int row, int pitchRows, int step)
    {
        if ((escape & AlongEscape.Negative) != 0)
        {
            slots.Add(new Slot(-step, pitchRows, row, false, phase, step, 1, LabelKind.TerminalShort));
        }

        if ((escape & AlongEscape.Positive) != 0)
        {
            slots.Add(new Slot(step, pitchRows, row, false, phase, step, 1, LabelKind.TerminalShort));
        }
    }

    private static void CollectRows(List<Slot> slots, LabelKind kind, LabelSearchRange range)
    {
        if (kind == LabelKind.Fit)
        {
            slots.Add(new Slot(0, 0, 0, false, 0, 0, 1, LabelKind.Fit));
        }

        AddSideRows(slots, kind, 1, range);
        AddSideRows(slots, kind, -1, range);
    }

    private static void AddSideRows(List<Slot> slots, LabelKind kind, int side, LabelSearchRange range)
    {
        for (int row = 1; row <= range.MaxRows; row++)
        {
            for (int shift = 0; shift < LabelLayoutConfig.AlongShiftVariants; shift++)
            {
                int alongSteps = shift == 0 ? 0 : shift == 1 ? -1 : 1;
                slots.Add(new Slot(alongSteps, row * side, row, kind == LabelKind.Fit, 1, shift, side, kind));
            }
        }
    }

    private static IReadOnlyList<LabelCandidate> MaterializeTop(LayoutLabel label, string textKey, List<Slot> slots, int cap, Dictionary<string, LabelCandidate>? created)
    {
        var order = new int[slots.Count];
        var scores = new SlotScore[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            order[i] = i;
            scores[i] = Score(label, slots[i]);
        }

        Array.Sort(order, (left, right) =>
        {
            int prefer = scores[left].CompareTo(scores[right]);
            return prefer != 0 ? prefer : left.CompareTo(right);
        });

        var top = new List<LabelCandidate>(cap);
        for (int i = 0; i < cap; i++)
        {
            top.Add(Take(label, textKey, slots[order[i]], created));
        }

        return top;
    }

    private static IReadOnlyList<LabelCandidate> MaterializeAll(LayoutLabel label, string textKey, List<Slot> slots, Dictionary<string, LabelCandidate>? created)
    {
        var all = new List<LabelCandidate>(slots.Count);
        for (int i = 0; i < slots.Count; i++)
        {
            all.Add(Take(label, textKey, slots[i], created));
        }

        return all;
    }

    private static LabelCandidate Take(LayoutLabel label, string textKey, Slot slot, Dictionary<string, LabelCandidate>? created)
    {
        LabelPoint position = Place(label, slot);
        string key = Key(slot.Side, slot.Phase, slot.Row, slot.Step, (position - label.DefaultPosition).Dot(label.Along));
        if (created != null && created.TryGetValue(key, out LabelCandidate? cached))
        {
            return cached;
        }

        LabelCandidate candidate = Create(label, textKey, position, slot.Row, slot.Fits, slot.Phase, slot.Step, slot.Side, slot.Kind);
        created?.Add(candidate.CandidateKey, candidate);
        return candidate;
    }

    private static SlotScore Score(LayoutLabel label, Slot slot)
    {
        LabelPoint position = Place(label, slot);
        double alongShift = (position - label.DefaultPosition).Dot(label.Along);
        double offset = Math.Abs((position - label.DefaultPosition).Dot(label.Normal));
        double alongStep = slot.Kind == LabelKind.TerminalShort ? TerminalStep(label) : label.AlongStep;
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        return new SlotScore(
            slot.Side < 0 ? 1 : 0,
            slot.Kind == LabelKind.TerminalShort && slot.Phase != 0 ? 1 : 0,
            slot.Fits && moved ? 1 : 0,
            LabelLayoutConfig.DistanceFromDefault(alongShift, offset, alongStep, label.Pitch),
            moved ? LeaderLength(label, position) : 0,
            Math.Abs(alongShift),
            Key(slot.Side, slot.Phase, slot.Row, slot.Step, alongShift));
    }

    private static string Key(int side, int phase, int row, int step, double alongShift) =>
        $"{side}:{phase}:{row}:{step}:{alongShift.ToString("G17", CultureInfo.InvariantCulture)}";

    private static LabelPoint Place(LayoutLabel label, Slot slot)
    {
        double along = slot.Kind == LabelKind.TerminalShort ? slot.AlongShift * TerminalStep(label) : slot.AlongShift * label.AlongStep;
        return label.DefaultPosition + (label.Along * along) + (label.Normal * (slot.PerpendicularShift * label.Pitch));
    }

    private static void Shelf(LayoutLabel label, LabelPoint position, out LabelPoint left, out LabelPoint right, out LabelPoint elbow, out LabelPoint end)
    {
        var halfWidth = label.Along * (label.Width * 0.5);
        left = position - halfWidth;
        right = position + halfWidth;
        var leftNearer = (left - label.Origin).Length <= (right - label.Origin).Length;
        elbow = leftNearer ? left : right;
        end = leftNearer ? right : left;
    }

    private static double LeaderLength(LayoutLabel label, LabelPoint position)
    {
        Shelf(label, position, out _, out _, out LabelPoint elbow, out LabelPoint end);
        return (elbow - label.Origin).Length + (end - elbow).Length;
    }

    private static LabelCandidate Create(LayoutLabel label, string textKey, LabelPoint position, int row, bool fits, int phase, int step, int side, LabelKind kind)
    {
        var up = new LabelPoint(-label.Along.Y, label.Along.X);
        Shelf(label, position, out LabelPoint left, out LabelPoint right, out LabelPoint elbow, out LabelPoint end);
        var lowerLeft = left - (up * label.BottomOffset);
        var lowerRight = right - (up * label.BottomOffset);
        var topLeft = lowerLeft + (up * label.Height);
        var topRight = lowerRight + (up * label.Height);
        var bottom = LabelBox.Between(lowerLeft, lowerRight);
        var top = LabelBox.Between(topLeft, topRight);
        var box = bottom.Union(top);
        var quad = new LabelQuad(lowerLeft, lowerRight, topRight, topLeft);
        var displacement = position - label.DefaultPosition;
        var alongShift = displacement.Dot(label.Along);
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        int movedFit = fits && moved ? 1 : 0;
        string candidateKey = Key(side, phase, row, step, alongShift);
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
