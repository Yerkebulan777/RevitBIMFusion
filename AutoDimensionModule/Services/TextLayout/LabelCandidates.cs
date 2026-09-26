using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelCandidates
{
    private readonly record struct Slot(int Row, int Phase, int Step, int Sign, int Side, LabelKind Kind);

    // WHY: PhaseB раньше OutOfRoom — край цепочки сперва вдоль размерной линии, даже если сдвиг наружу выводит из помещения.
    // На самой линии (ряд 0) ближний шаг раньше направления: с обеих сторон — ближайший свободный, направление решает ничью.
    // Шаг, а не Distance: сдвиги ← и → равны лишь с точностью до округления.
    private readonly record struct SlotScore(int OppositeSide, int PhaseB, int OutOfRoom, int Row, int Step, int AgainstPreferred, double Distance, double LeaderLength, double AlongShift, string CandidateKey) : IComparable<SlotScore>
    {
        private int LineStep => Row == 0 ? Step : 0;

        public int CompareTo(SlotScore other)
        {
            int order = (OppositeSide, PhaseB, OutOfRoom, Row, LineStep, AgainstPreferred, Distance, LeaderLength, AlongShift)
                .CompareTo((other.OppositeSide, other.PhaseB, other.OutOfRoom, other.Row, other.LineStep, other.AgainstPreferred, other.Distance, other.LeaderLength, other.AlongShift));
            return order != 0 ? order : string.CompareOrdinal(CandidateKey, other.CandidateKey);
        }
    }

    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, LabelRole role) =>
        [.. Enumerate(label, role, created: null).Take(LabelLayoutConfig.MaxCandidatesPerLabel)];

    internal static IEnumerable<LabelCandidate> Enumerate(LayoutLabel label, LabelRole role, Dictionary<string, LabelCandidate>? created)
    {
        var slots = new List<Slot>(SlotCapacity(role.Kind, role.Directions));
        CollectSlots(slots, role);
        string textKey = TextKey(label);
        AlongDirection preferred = role.AlongPreference;
        var order = new int[slots.Count];
        var scores = new SlotScore[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            order[i] = i;
            scores[i] = Score(label, slots[i], preferred);
        }

        Array.Sort(order, (left, right) =>
        {
            int prefer = scores[left].CompareTo(scores[right]);
            return prefer != 0 ? prefer : left.CompareTo(right);
        });

        foreach (int slot in order)
        {
            yield return GetOrCreate(label, textKey, slots[slot], created, preferred, scores[slot].OutOfRoom);
        }
    }

    internal static LabelCandidate Default(LayoutLabel label) => Default(label, TextKey(label));

    // WHY: пул края цепочки не даёт чужой знак вдоль; колонка — тот же сдвиг лидера, ряд выше.
    internal static LabelCandidate ColumnCandidate(LayoutLabel label, LabelCandidate locked, int row)
    {
        LabelPoint position = label.DefaultPosition
            + (label.Along * locked.AlongShift)
            + (label.Normal * (locked.Side * LabelLayoutConfig.PerpOffset(row, label.Pitch)));
        int sign = locked.AlongShift < -LabelLayoutConfig.GeometryToleranceFt ? -1 : 1;
        return Create(
            label,
            TextKey(label),
            position,
            row,
            row <= 0 ? 0 : 1,
            locked.Step,
            locked.Side,
            LabelKind.RowShort,
            sign,
            AlongDirection.None,
            OutOfRoom(label, position));
    }

    private static LabelCandidate Default(LayoutLabel label, string textKey) => Create(label, textKey, label.DefaultPosition, 0, 0, 0, 1, LabelKind.Fit);

    internal static int ComparePreference(LabelCandidate left, LabelCandidate right)
    {
        var leftScore = new SlotScore(
            left.Side < 0 ? 1 : 0,
            left.Kind == LabelKind.LineShort && left.Phase != 0 ? 1 : 0,
            left.OutOfRoom,
            left.Row,
            left.Step,
            left.AgainstPreferred,
            left.DistanceFromDefault,
            left.LeaderLength,
            Math.Abs(left.AlongShift),
            left.CandidateKey);
        var rightScore = new SlotScore(
            right.Side < 0 ? 1 : 0,
            right.Kind == LabelKind.LineShort && right.Phase != 0 ? 1 : 0,
            right.OutOfRoom,
            right.Row,
            right.Step,
            right.AgainstPreferred,
            right.DistanceFromDefault,
            right.LeaderLength,
            Math.Abs(right.AlongShift),
            right.CandidateKey);
        return leftScore.CompareTo(rightScore);
    }

    private static int SlotCapacity(LabelKind kind, AlongDirection directions)
    {
        if (kind == LabelKind.Fit)
        {
            return 1;
        }

        int steps = LabelLayoutConfig.MaxSearchSteps;
        int raised = steps * LabelLayoutConfig.RaisedAlongSteps * 2;
        if (kind != LabelKind.LineShort)
        {
            return 2 * raised;
        }

        int signs = ((directions & AlongDirection.Negative) != 0 ? 1 : 0) + ((directions & AlongDirection.Positive) != 0 ? 1 : 0);
        return (steps * signs) + (steps * LabelLayoutConfig.RaisedAlongSteps * signs) + raised;
    }

    private static void CollectSlots(List<Slot> slots, LabelRole role)
    {
        if (role.Kind == LabelKind.Fit)
        {
            slots.Add(new Slot(0, 0, 0, 0, 1, LabelKind.Fit));
            return;
        }

        int steps = LabelLayoutConfig.MaxSearchSteps;
        if (role.Kind == LabelKind.LineShort)
        {
            AddSlots(slots, role.Directions, 0, 0, 0, steps, 1, LabelKind.LineShort);
            AddSlots(slots, role.Directions, 1, 1, steps, LabelLayoutConfig.RaisedAlongSteps, 1, LabelKind.LineShort);
        }
        else
        {
            AddSlots(slots, AlongDirection.Both, 1, 1, steps, LabelLayoutConfig.RaisedAlongSteps, 1, LabelKind.RowShort);
        }

        AddSlots(slots, AlongDirection.Both, 1, 1, steps, LabelLayoutConfig.RaisedAlongSteps, -1, LabelKind.RowShort);
    }

    private static void AddSlots(List<Slot> slots, AlongDirection directions, int phase, int firstRow, int lastRow, int maxStep, int side, LabelKind kind)
    {
        for (int row = firstRow; row <= lastRow; row++)
        {
            for (int step = 1; step <= maxStep; step++)
            {
                if ((directions & AlongDirection.Negative) != 0)
                {
                    slots.Add(new Slot(row, phase, step, -1, side, kind));
                }

                if ((directions & AlongDirection.Positive) != 0)
                {
                    slots.Add(new Slot(row, phase, step, 1, side, kind));
                }
            }
        }
    }

    private static LabelCandidate GetOrCreate(LayoutLabel label, string textKey, Slot slot, Dictionary<string, LabelCandidate>? created, AlongDirection preferred, int outOfRoom)
    {
        LabelPoint position = Place(label, slot);
        string key = Key(slot.Side, slot.Phase, slot.Row, slot.Step, (position - label.DefaultPosition).Dot(label.Along));
        if (created != null && created.TryGetValue(key, out LabelCandidate? cached))
        {
            return cached;
        }

        LabelCandidate candidate = Create(label, textKey, position, slot.Row, slot.Phase, slot.Step, slot.Side, slot.Kind, slot.Sign, preferred, outOfRoom);
        created?.Add(candidate.CandidateKey, candidate);
        return candidate;
    }

    private static SlotScore Score(LayoutLabel label, Slot slot, AlongDirection preferred)
    {
        LabelPoint position = Place(label, slot);
        double alongShift = (position - label.DefaultPosition).Dot(label.Along);
        double offset = Math.Abs((position - label.DefaultPosition).Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        return new SlotScore(
            slot.Side < 0 ? 1 : 0,
            slot.Kind == LabelKind.LineShort && slot.Phase != 0 ? 1 : 0,
            OutOfRoom(label, position),
            slot.Row,
            slot.Step,
            AgainstPreferred(slot.Sign, preferred),
            LabelLayoutConfig.DistanceFromDefault(alongShift, offset, label.AlongStep, label.Pitch),
            moved ? LeaderLength(label, position) : 0,
            Math.Abs(alongShift),
            Key(slot.Side, slot.Phase, slot.Row, slot.Step, alongShift));
    }

    private static int OutOfRoom(LayoutLabel label, LabelPoint position) =>
        label.StaysInRoom is { } stays && !stays(position) ? 1 : 0;

    private static int AgainstPreferred(int sign, AlongDirection preferred)
    {
        if (sign == 0 || preferred is not (AlongDirection.Negative or AlongDirection.Positive))
        {
            return 0;
        }

        return (sign < 0 ? AlongDirection.Negative : AlongDirection.Positive) == preferred ? 0 : 1;
    }

    private static string Key(int side, int phase, int row, int step, double alongShift) =>
        $"{side}:{phase}:{row}:{step}:{alongShift.ToString("G17", CultureInfo.InvariantCulture)}";

    private static LabelPoint Place(LayoutLabel label, Slot slot)
    {
        double along = slot.Sign * LabelLayoutConfig.AlongOffset(slot.Step, label.Width, label.AlongStep);
        return label.DefaultPosition + (label.Along * along) + (label.Normal * (slot.Side * LabelLayoutConfig.PerpOffset(slot.Row, label.Pitch)));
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

    private static LabelCandidate Create(LayoutLabel label, string textKey, LabelPoint position, int row, int phase, int step, int side, LabelKind kind, int sign = 0, AlongDirection preferred = AlongDirection.None, int outOfRoom = 0)
    {
        var up = new LabelPoint(-label.Along.Y, label.Along.X);
        Shelf(label, position, out LabelPoint left, out LabelPoint right, out LabelPoint elbow, out LabelPoint end);
        var bottomShift = up * (label.TextOffset - label.BottomOffset);
        var lowerLeft = left + bottomShift;
        var lowerRight = right + bottomShift;
        var topLeft = lowerLeft + (up * label.Height);
        var topRight = lowerRight + (up * label.Height);
        var box = LabelBox.Between(lowerLeft, lowerRight).Union(LabelBox.Between(topLeft, topRight));
        var displacement = position - label.DefaultPosition;
        var alongShift = displacement.Dot(label.Along);
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        string candidateKey = Key(side, phase, row, step, alongShift);
        double distance = LabelLayoutConfig.DistanceFromDefault(alongShift, offset, label.AlongStep, label.Pitch);
        return new LabelCandidate(position, box, label.Origin, elbow, end, moved, alongShift, row, phase, step, side, kind, textKey, candidateKey, DistanceFromDefault: distance, AgainstPreferred: AgainstPreferred(sign, preferred), OutOfRoom: outOfRoom);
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
