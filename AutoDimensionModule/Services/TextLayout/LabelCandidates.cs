using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelCandidates
{
    private readonly record struct Slot(int Row, int Step, int Sign, int Side);

    // Сначала внутри помещения. У LineShort линия раньше рядов. Шаг, не Distance: ← и → равны лишь до округления.
    // В том же (или более близком) ряду дальний шаг на своей хуже ближнего на обратной; далёкий ряд не бьёт свой step 5.
    private readonly record struct SlotScore(int OutOfRoom, int OffLine, int Row, int FarAlong, int OppositeSide, int LineStep, int AgainstPreferred, double Distance, double LeaderLength, double AlongShift, string CandidateKey) : IComparable<SlotScore>
    {
        internal static SlotScore Of(int side, int outOfRoom, int row, int step, int againstPreferred, double distance, double leaderLength, double alongShift, string candidateKey) =>
            new(
                outOfRoom,
                row > 0 ? 1 : 0,
                row,
                step > LabelLayoutConfig.PreferOwnSideMaxStep ? 1 : 0,
                side < 0 ? 1 : 0,
                row == 0 ? step : 0,
                againstPreferred,
                distance,
                leaderLength,
                Math.Abs(alongShift),
                candidateKey);

        public int CompareTo(SlotScore other)
        {
            int order = (OutOfRoom, OffLine, Row, FarAlong, OppositeSide, LineStep, AgainstPreferred, Distance, LeaderLength, AlongShift)
                .CompareTo((other.OutOfRoom, other.OffLine, other.Row, other.FarAlong, other.OppositeSide, other.LineStep, other.AgainstPreferred, other.Distance, other.LeaderLength, other.AlongShift));
            return order != 0 ? order : string.CompareOrdinal(CandidateKey, other.CandidateKey);
        }
    }

    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, LabelRole role) =>
        [.. Enumerate(label, role, created: null)];

    internal static IEnumerable<LabelCandidate> Enumerate(LayoutLabel label, LabelRole role, Dictionary<string, LabelCandidate>? created)
    {
        var slots = new List<Slot>();
        CollectSlots(slots, label, role);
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

    internal static LabelCandidate Default(LayoutLabel label) => Create(label, TextKey(label), label.DefaultPosition, 0, 0, 1);

    // WHY: колонка — тот же сдвиг вдоль, что у первого в столбике, ряд выше.
    // alongShift: null — как у locked; иначе ёлочка (± шаг от колонки).
    internal static LabelCandidate ColumnCandidate(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        LabelPoint position = label.DefaultPosition
            + (label.Along * shift)
            + (label.Normal * (locked.Side * LabelLayoutConfig.RowOffset(row, label.RowPitch)));
        int sign = shift < -LabelLayoutConfig.GeometryToleranceFt ? -1 : Math.Abs(shift) <= LabelLayoutConfig.GeometryToleranceFt ? 0 : 1;
        return Create(
            label,
            TextKey(label),
            position,
            row,
            locked.Step,
            locked.Side,
            sign,
            AlongDirection.None,
            OutOfRoom(label, position));
    }

    // Ёлочка: сначала колонка (как locked), затем ± AlongPitch — раньше тот, что ближе к Origin.
    internal static IEnumerable<LabelCandidate> HerringboneCandidates(LayoutLabel label, LabelCandidate locked, int row)
    {
        yield return ColumnCandidate(label, locked, row);

        double pitch = label.AlongPitch;
        double positive = locked.AlongShift + pitch;
        double negative = locked.AlongShift - pitch;
        bool preferPositive = AlongFromOrigin(label, positive) <= AlongFromOrigin(label, negative);
        yield return ColumnCandidate(label, locked, row, preferPositive ? positive : negative);
        yield return ColumnCandidate(label, locked, row, preferPositive ? negative : positive);
    }

    private static double AlongFromOrigin(LayoutLabel label, double alongShift) =>
        Math.Abs((label.DefaultPosition + (label.Along * alongShift) - label.Origin).Dot(label.Along));

    internal static int ComparePreference(LabelCandidate left, LabelCandidate right) => Score(left).CompareTo(Score(right));

    private static SlotScore Score(LabelCandidate candidate) =>
        SlotScore.Of(candidate.Side, candidate.OutOfRoom, candidate.Row, candidate.Step, candidate.AgainstPreferred, candidate.DistanceFromDefault, candidate.LeaderLength, candidate.AlongShift, candidate.CandidateKey);

    private static void CollectSlots(List<Slot> slots, LayoutLabel label, LabelRole role)
    {
        if (role.Kind == LabelKind.Fit)
        {
            slots.Add(new Slot(0, 0, 0, 1));
            return;
        }

        if (role.Kind == LabelKind.LineShort)
        {
            // RoomAlong: больше шагов на линии, чтобы выехать из стены без ряда.
            int lineSteps = label.HasRoomAlong ? LabelLayoutConfig.RaisedAlongSteps : LabelLayoutConfig.MaxLineSteps;
            AddLine(slots, role.Directions, lineSteps);
            AddRaised(slots, role.Directions, 1);
        }
        else
        {
            AddRaised(slots, AlongDirection.Both, 1);
        }

        AddRaised(slots, AlongDirection.Both, -1);
    }

    private static void AddLine(List<Slot> slots, AlongDirection directions, int maxStep) =>
        AddRow(slots, directions, 0, maxStep, 1);

    // Ряды 1…MaxRows по сторону side, шаги 1…RaisedAlongSteps.
    private static void AddRaised(List<Slot> slots, AlongDirection directions, int side)
    {
        for (int row = 1; row <= LabelLayoutConfig.MaxRows; row++)
        {
            AddRow(slots, directions, row, LabelLayoutConfig.RaisedAlongSteps, side);
        }
    }

    private static void AddRow(List<Slot> slots, AlongDirection directions, int row, int maxStep, int side)
    {
        for (int step = 1; step <= maxStep; step++)
        {
            if ((directions & AlongDirection.Negative) != 0)
            {
                slots.Add(new Slot(row, step, -1, side));
            }

            if ((directions & AlongDirection.Positive) != 0)
            {
                slots.Add(new Slot(row, step, 1, side));
            }
        }
    }

    private static LabelCandidate GetOrCreate(LayoutLabel label, string textKey, Slot slot, Dictionary<string, LabelCandidate>? created, AlongDirection preferred, int outOfRoom)
    {
        LabelPoint position = Place(label, slot);
        string key = Key(slot.Side, slot.Row, slot.Step, (position - label.DefaultPosition).Dot(label.Along));
        if (created != null && created.TryGetValue(key, out LabelCandidate? cached))
        {
            return cached;
        }

        LabelCandidate candidate = Create(label, textKey, position, slot.Row, slot.Step, slot.Side, slot.Sign, preferred, outOfRoom);
        created?.Add(candidate.CandidateKey, candidate);
        return candidate;
    }

    private static SlotScore Score(LayoutLabel label, Slot slot, AlongDirection preferred)
    {
        LabelPoint position = Place(label, slot);
        double alongShift = (position - label.DefaultPosition).Dot(label.Along);
        double offset = Math.Abs((position - label.DefaultPosition).Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        return SlotScore.Of(
            slot.Side,
            OutOfRoom(label, position),
            slot.Row,
            slot.Step,
            AgainstPreferred(slot.Sign, preferred),
            LabelLayoutConfig.DistanceFromDefault(alongShift, offset, label.AlongPitch, label.RowPitch),
            moved ? LeaderLength(label, position) : 0,
            alongShift,
            Key(slot.Side, slot.Row, slot.Step, alongShift));
    }

    // Помещение проверяется по центру рамки текста, не по точке на линии.
    private static int OutOfRoom(LayoutLabel label, LabelPoint position) =>
        label.StaysInRoom is { } stays && !stays(FrameCenter(label, position)) ? 1 : 0;

    private static LabelPoint FrameCenter(LayoutLabel label, LabelPoint position) =>
        position + (label.Along.Perp * (label.TextOffset - label.BottomOffset + (label.Height / 2)));

    private static int AgainstPreferred(int sign, AlongDirection preferred)
    {
        if (sign == 0 || preferred is not (AlongDirection.Negative or AlongDirection.Positive))
        {
            return 0;
        }

        return (sign < 0 ? AlongDirection.Negative : AlongDirection.Positive) == preferred ? 0 : 1;
    }

    private static string Key(int side, int row, int step, double alongShift) =>
        $"{side}:{row}:{step}:{alongShift.ToString("G17", CultureInfo.InvariantCulture)}";

    private static LabelPoint Place(LayoutLabel label, Slot slot)
    {
        double along = slot.Sign * LabelLayoutConfig.AlongOffset(slot.Step, label.Width, label.AlongPitch);
        return label.DefaultPosition + (label.Along * along) + (label.Normal * (slot.Side * LabelLayoutConfig.RowOffset(slot.Row, label.RowPitch)));
    }

    private static void Shelf(LayoutLabel label, LabelPoint position, out LabelPoint elbow, out LabelPoint end)
    {
        var halfWidth = label.Along * (label.Width * 0.5);
        var left = position - halfWidth;
        var right = position + halfWidth;
        var leftNearer = (left - label.Origin).Length <= (right - label.Origin).Length;
        elbow = leftNearer ? left : right;
        end = leftNearer ? right : left;
    }

    private static double LeaderLength(LayoutLabel label, LabelPoint position)
    {
        Shelf(label, position, out LabelPoint elbow, out LabelPoint end);
        return (elbow - label.Origin).Length + (end - elbow).Length;
    }

    private static LabelCandidate Create(LayoutLabel label, string textKey, LabelPoint position, int row, int step, int side, int sign = 0, AlongDirection preferred = AlongDirection.None, int outOfRoom = 0)
    {
        Shelf(label, position, out LabelPoint elbow, out LabelPoint end);
        var center = FrameCenter(label, position);
        var frame = new LabelQuad(center, label.Along, label.Width / 2, label.Height / 2);
        var displacement = position - label.DefaultPosition;
        var alongShift = displacement.Dot(label.Along);
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryToleranceFt || Math.Abs(alongShift) > LabelLayoutConfig.GeometryToleranceFt;
        string candidateKey = Key(side, row, step, alongShift);
        double distance = LabelLayoutConfig.DistanceFromDefault(alongShift, offset, label.AlongPitch, label.RowPitch);
        return new LabelCandidate(position, frame, label.Origin, elbow, end, moved, alongShift, row, step, side, textKey, candidateKey, DistanceFromDefault: distance, AgainstPreferred: AgainstPreferred(sign, preferred), OutOfRoom: outOfRoom);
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
