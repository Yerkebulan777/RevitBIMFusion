using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelCandidates
{
    private readonly record struct Slot(int Row, int Step, int Sign, int Side);

    private readonly record struct SlotScore(int LineFallback, int DirectionFirst, int OffLine, int Ring, int FarAlong, int RoomTier, double Reach, int OppositeSide, int LineStep, int AgainstPreferred, double Distance, double LeaderLength, double AlongShift, string CandidateKey) : IComparable<SlotScore>
    {
        internal static SlotScore Of(int side, int row, int step, double reach, int againstPreferred, int outOfRoom, double distance, double leaderLength, double alongShift, string candidateKey, bool isLineFallback = false, bool isPrimaryLine = false, bool directionFirst = false, bool directionOverRoom = false) =>
            new(
                isLineFallback ? 1 : isPrimaryLine ? -1 : 0,
                directionFirst ? againstPreferred : 0,
                row > 0 ? 1 : 0,
                (int)reach,
                step >= LabelLayoutConfig.MaxAlongSteps ? 1 : 0,
                directionOverRoom ? (againstPreferred * 2) + outOfRoom : outOfRoom,
                reach,
                side < 0 ? 1 : 0,
                row == 0 ? step : 0,
                againstPreferred,
                distance,
                leaderLength,
                Math.Abs(alongShift),
                candidateKey);

        public int CompareTo(SlotScore other)
        {
            int order = (LineFallback, DirectionFirst, OffLine, Ring, FarAlong, RoomTier, Reach, OppositeSide, LineStep, AgainstPreferred, Distance, LeaderLength, AlongShift)
                .CompareTo((other.LineFallback, other.DirectionFirst, other.OffLine, other.Ring, other.FarAlong, other.RoomTier, other.Reach, other.OppositeSide, other.LineStep, other.AgainstPreferred, other.Distance, other.LeaderLength, other.AlongShift));
            return order != 0 ? order : string.CompareOrdinal(CandidateKey, other.CandidateKey);
        }
    }

    internal static IReadOnlyList<LabelCandidate> Build(LayoutLabel label, LabelRole role) =>
        [.. Enumerate(label, role, created: null)];

    internal static IEnumerable<LabelCandidate> Enumerate(LayoutLabel label, LabelRole role, Dictionary<string, LabelCandidate>? created)
    {
        string textKey = TextKey(label);
        AlongDirection preferred = role.AlongPreference;
        bool defaultFirst = false;
        if (role.Kind == LabelKind.Fit)
        {
            var staff = new Slot(0, 0, 0, 1);
            SlotScore score = Score(label, staff, preferred, role);
            // Нулевые вылет и выход из помещения делают штатный слот лучшим без сортировки остальных.
            defaultFirst = score.Reach == 0 && score.RoomTier == 0;
            if (defaultFirst)
            {
                yield return GetOrCreate(label, textKey, staff, created, preferred, score.Reach, false, false, role.DirectionOverRoom);
            }
        }

        var slots = new List<Slot>();
        CollectSlots(slots, label, role);
        if (defaultFirst)
        {
            slots.RemoveAt(0);
        }

        var order = new int[slots.Count];
        var scores = new SlotScore[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            order[i] = i;
        }

        if (!role.GroupEdge)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                scores[i] = Score(label, slots[i], preferred, role);
            }

            Array.Sort(order, (left, right) =>
            {
                int prefer = scores[left].CompareTo(scores[right]);
                return prefer != 0 ? prefer : left.CompareTo(right);
            });
        }

        foreach (int slot in order)
        {
            SlotScore score = role.GroupEdge ? Score(label, slots[slot], preferred, role) : scores[slot];
            yield return GetOrCreate(label, textKey, slots[slot], created, preferred, score.Reach, score.LineFallback > 0, score.LineFallback < 0, role.DirectionOverRoom);
        }
    }

    internal static LabelCandidate Default(LayoutLabel label) => Create(label, TextKey(label), label.DefaultPosition, 0, 0, 1);

    internal static LabelCandidate ColumnCandidate(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        LabelPoint position = label.DefaultPosition
            + (label.Along * shift)
            + (label.Normal * (locked.Side * LabelLayoutConfig.RowOffset(row, label.RowPitch)));
        int sign = shift < -LabelLayoutConfig.GeometryTolerance ? -1 : Math.Abs(shift) <= LabelLayoutConfig.GeometryTolerance ? 0 : 1;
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
        SlotScore.Of(candidate.Side, candidate.Row, candidate.Step, candidate.Reach, candidate.AgainstPreferred, candidate.OutOfRoom, candidate.DistanceFromDefault, candidate.LeaderLength, candidate.AlongShift, candidate.CandidateKey, candidate.IsLineFallback, candidate.IsPrimaryLine, directionOverRoom: candidate.DirectionOverRoom);

    private static void CollectSlots(List<Slot> slots, LayoutLabel label, LabelRole role)
    {
        if (role.Kind == LabelKind.Fit)
        {
            slots.Add(new Slot(0, 0, 0, 1));
            double endGap = label.Height * LabelLayoutConfig.SegmentEndGapHeightFactor;
            double maxShift = ((label.Length - label.Width) * 0.5) - endGap;
            double defaultAlong = (label.DefaultPosition - label.Origin).Dot(label.Along);
            for (int step = 1; step <= LabelLayoutConfig.MaxAlongSteps; step++)
            {
                double shift = LabelLayoutConfig.AlongOffset(step, label.Height, label.AlongPitch);
                if (Math.Abs(defaultAlong - shift) <= maxShift + LabelLayoutConfig.GeometryTolerance)
                {
                    slots.Add(new Slot(0, step, -1, 1));
                }
                if (Math.Abs(defaultAlong + shift) <= maxShift + LabelLayoutConfig.GeometryTolerance)
                {
                    slots.Add(new Slot(0, step, 1, 1));
                }
            }

            AddRaised(slots, AlongDirection.Both, 1);
            AddRaised(slots, AlongDirection.Both, -1);
            return;
        }

        if (role.GroupEdge)
        {
            CollectEdgeSlots(slots, role);
            return;
        }

        AddRow(slots, role.LineDirections, 0, LabelLayoutConfig.MaxAlongSteps, 1);
        if (role.Kind == LabelKind.LineShort)
        {
            AddRaised(slots, role.Directions, 1);
        }
        else
        {
            AddRaised(slots, AlongDirection.Both, 1);
        }

        AddRaised(slots, AlongDirection.Both, -1);
    }

    private static void CollectEdgeSlots(List<Slot> slots, LabelRole role)
    {
        AlongDirection outward = role.Preferred;
        if (role.LineDirections != AlongDirection.None)
        {
            AddRow(slots, outward, 1, LabelLayoutConfig.EdgeAlongSteps, 1);
            AddRow(slots, role.LineDirections, 0, LabelLayoutConfig.EdgeLineSteps, 1);
            return;
        }

        int near = LabelLayoutConfig.EdgeNearRows;
        foreach ((int first, int last) in new[] { (1, near), (near + 1, LabelLayoutConfig.MaxRows) })
        {
            foreach (int side in new[] { 1, -1 })
            {
                for (int row = first; row <= last; row++)
                {
                    AddRow(slots, outward, row, LabelLayoutConfig.EdgeAlongSteps, side);
                }
            }
        }
    }

    private static void AddRaised(List<Slot> slots, AlongDirection directions, int side)
    {
        for (int row = 1; row <= LabelLayoutConfig.MaxRows; row++)
        {
            AddRow(slots, directions, row, LabelLayoutConfig.MaxAlongSteps, side);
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

    private static LabelCandidate GetOrCreate(LayoutLabel label, string textKey, Slot slot, Dictionary<string, LabelCandidate>? created, AlongDirection preferred, double reach, bool isLineFallback, bool isPrimaryLine, bool directionOverRoom)
    {
        LabelPoint position = Place(label, slot);
        string key = Key(slot.Side, slot.Row, slot.Step, (position - label.DefaultPosition).Dot(label.Along));
        if (created != null && created.TryGetValue(key, out LabelCandidate? cached))
        {
            return cached;
        }

        LabelCandidate candidate = Create(label, textKey, position, slot.Row, slot.Step, slot.Side, slot.Sign, preferred, OutOfRoom(label, position), reach) with { IsLineFallback = isLineFallback, IsPrimaryLine = isPrimaryLine, DirectionOverRoom = label.HasRoomAlong || directionOverRoom };
        created?.Add(candidate.CandidateKey, candidate);
        return candidate;
    }

    private static SlotScore Score(LayoutLabel label, Slot slot, AlongDirection preferred, LabelRole role)
    {
        LabelPoint position = Place(label, slot);
        double alongShift = (position - label.DefaultPosition).Dot(label.Along);
        double offset = Math.Abs((position - label.DefaultPosition).Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryTolerance || Math.Abs(alongShift) > LabelLayoutConfig.GeometryTolerance;
        return SlotScore.Of(
            slot.Side,
            slot.Row,
            slot.Step,
            ReachFromOrigin(label, position, slot.Row),
            AgainstPreferred(slot.Sign, preferred),
            OutOfRoom(label, position),
            LabelLayoutConfig.DistanceFromDefault(alongShift, offset, label.AlongPitch, label.RowPitch),
            moved ? LeaderLength(label, position) : 0,
            alongShift,
            Key(slot.Side, slot.Row, slot.Step, alongShift),
            role.Kind == LabelKind.RowShort && slot.Row == 0,
            role.Kind == LabelKind.LineShort && role.LineDirections == role.Directions && slot.Row == 0,
            role.DirectionFirst,
            label.HasRoomAlong || role.DirectionOverRoom);
    }

    private static double ReachFromOrigin(LayoutLabel label, LabelPoint position, int row)
    {
        if (!(label.RowPitch > LabelLayoutConfig.GeometryTolerance))
        {
            return 0;
        }

        double along = (position - label.Origin).Dot(label.Along);
        return Math.Round(Math.Sqrt((along * along) + Math.Pow(LabelLayoutConfig.RowOffset(row, label.RowPitch), 2)) / label.RowPitch, 6);
    }

    private static int OutOfRoom(LayoutLabel label, LabelPoint position) =>
        label.StaysInRoom is { } stays && !stays(FrameCenter(label, position)) ? 1 : 0;

    private static LabelPoint FrameCenter(LayoutLabel label, LabelPoint position) =>
        position + (label.Along.Perp * (label.GlyphLift - label.BottomPad + (label.Height / 2)));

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
        double along = slot.Sign * LabelLayoutConfig.AlongOffset(slot.Step, label.Height, label.AlongPitch);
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

    private static LabelCandidate Create(LayoutLabel label, string textKey, LabelPoint position, int row, int step, int side, int sign = 0, AlongDirection preferred = AlongDirection.None, int outOfRoom = 0, double? reach = null)
    {
        Shelf(label, position, out LabelPoint elbow, out LabelPoint end);
        var center = FrameCenter(label, position);
        var frame = new LabelQuad(center, label.Along, label.Width / 2, label.Height / 2);
        var displacement = position - label.DefaultPosition;
        var alongShift = displacement.Dot(label.Along);
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryTolerance || Math.Abs(alongShift) > LabelLayoutConfig.GeometryTolerance;
        string candidateKey = Key(side, row, step, alongShift);
        double distance = LabelLayoutConfig.DistanceFromDefault(alongShift, offset, label.AlongPitch, label.RowPitch);
        return new LabelCandidate(position, frame, label.Origin, elbow, end, moved, alongShift, row, step, side, textKey, candidateKey, DistanceFromDefault: distance, AgainstPreferred: AgainstPreferred(sign, preferred), OutOfRoom: outOfRoom, Reach: reach ?? ReachFromOrigin(label, position, row)) { DirectionOverRoom = label.HasRoomAlong };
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
