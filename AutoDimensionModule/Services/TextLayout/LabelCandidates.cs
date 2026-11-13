using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelCandidates
{
    // Along: explicit signed shift (segment-end slide of a fitting text); NaN means the step formula.
    private readonly record struct Slot(int Row, int Step, int Sign, int Side, double Along = double.NaN);

    private readonly record struct SlotScore(int LineFallback, int DirectionFirst, int OffLine, int Ring, int FarAlong, int RoomTier, double Reach, int OppositeSide, int LineStep, int AgainstPreferred, double Distance, double LeaderLength, double AlongShift, int Row, int Step, string? CandidateKey) : IComparable<SlotScore>
    {
        internal string Key => CandidateKey ?? BuildCandidateKey(OppositeSide != 0 ? -1 : 1, Row, Step, AlongShift);

        internal static SlotScore Create(int side, int row, int step, double reach, int againstPreferred, int outOfRoom, double distance, double leaderLength, double alongShift, string? candidateKey, bool isLineFallback = false, bool isPrimaryLine = false, bool directionFirst = false, bool directionOverRoom = false) =>
            new(
                isLineFallback ? 1 : isPrimaryLine ? -1 : 0,
                directionFirst ? againstPreferred : 0,
                row > 0 ? 1 : 0,
                // Raised slots: own side rows 1-3, then the opposite side rows 1-3, then rows 4+ (own side first);
                // inside a tier row by row, each row preferred direction first and then the opposite one.
                row > 0 ? ((((row > LabelLayoutConfig.MaxStandaloneRows ? 2 : 0) + (side < 0 ? 1 : 0)) * 100) + (row * 2) + againstPreferred) : (int)reach,
                step >= LabelLayoutConfig.MaxAlongSteps ? 1 : 0,
                directionOverRoom ? (againstPreferred * 2) + outOfRoom : outOfRoom,
                reach,
                side < 0 ? 1 : 0,
                row == 0 ? step : 0,
                againstPreferred,
                RoundPreference(distance),
                RoundPreference(leaderLength),
                RoundPreference(alongShift),
                row,
                step,
                candidateKey);

        public int CompareTo(SlotScore other) => ComparePreference(in other);

        // Сравнение по readonly-ссылке: SlotScore — крупная структура, копировать её на каждом
        // из ~10^8 сравнений при сортировке слотов дорого.
        internal int ComparePreference(in SlotScore other)
        {
            // CandidateKey намеренно не сравнивается здесь: он разрешает только полное равенство
            // полей и сравнивается отдельно через string.CompareOrdinal (см. сортировку слотов).
            int order = LineFallback.CompareTo(other.LineFallback);
            order = order != 0 ? order : DirectionFirst.CompareTo(other.DirectionFirst);
            order = order != 0 ? order : OffLine.CompareTo(other.OffLine);
            order = order != 0 ? order : Ring.CompareTo(other.Ring);
            order = order != 0 ? order : FarAlong.CompareTo(other.FarAlong);
            order = order != 0 ? order : RoomTier.CompareTo(other.RoomTier);
            order = order != 0 ? order : AgainstPreferred.CompareTo(other.AgainstPreferred);
            order = order != 0 ? order : Reach.CompareTo(other.Reach);
            order = order != 0 ? order : OppositeSide.CompareTo(other.OppositeSide);
            order = order != 0 ? order : LineStep.CompareTo(other.LineStep);
            order = order != 0 ? order : Distance.CompareTo(other.Distance);
            order = order != 0 ? order : LeaderLength.CompareTo(other.LeaderLength);
            return order != 0 ? order : Math.Abs(AlongShift).CompareTo(Math.Abs(other.AlongShift));
        }
    }

    internal static IReadOnlyList<LabelCandidate> BuildCandidates(LayoutLabel label, LabelRole role) =>
        [.. EnumerateCandidates(label, role, created: null)];

    internal static IEnumerable<LabelCandidate> EnumerateCandidates(LayoutLabel label, LabelRole role, Dictionary<LabelSlotKey, LabelCandidate>? created)
    {
        string textKey = BuildTextKey(label);
        AlongDirection preferred = role.AlongPreference;
        bool defaultFirst = false;
        if (role.Kind == LabelKind.Fit)
        {
            var staff = new Slot(0, 0, 0, 1);
            LabelPoint staffPosition = CalculateSlotPosition(label, staff);
            int staffOutOfRoom = GetOutOfRoomPenalty(label, staffPosition);
            SlotScore score = CalculatePreference(label, staff, preferred, role, staffPosition, staffOutOfRoom);
            // Нулевые вылет и выход из помещения делают штатный слот лучшим без сортировки остальных.
            defaultFirst = score.Reach == 0 && score.RoomTier == 0;
            if (defaultFirst)
            {
                yield return GetOrCreate(label, textKey, staff, created, preferred, score.Reach, false, false, role.DirectionOverRoom, staffPosition, staffOutOfRoom);
            }
        }

        var slots = new List<Slot>();
        CollectCandidateSlots(slots, label, role);
        if (defaultFirst)
        {
            slots.RemoveAt(0);
        }

        var order = new int[slots.Count];
        SlotScore[] scores = role.GroupEdge ? [] : new SlotScore[slots.Count];
        LabelPoint[] positions = role.GroupEdge ? [] : new LabelPoint[slots.Count];
        int[] penalties = role.GroupEdge ? [] : new int[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            order[i] = i;
            if (!role.GroupEdge)
            {
                positions[i] = CalculateSlotPosition(label, slots[i]);
                penalties[i] = GetOutOfRoomPenalty(label, positions[i]);
                scores[i] = CalculatePreference(label, slots[i], preferred, role, positions[i], penalties[i]);
            }
        }

        if (!role.GroupEdge)
        {
            // Ключ-строка нужен только на равенстве остальных критериев; кешируем по слоту, чтобы не строить его снова на каждом сравнении.
            string?[] keys = new string?[slots.Count];
            string KeyAt(int index) => keys[index] ??= scores[index].Key;
            Array.Sort(order, (left, right) =>
            {
                int prefer = scores[left].ComparePreference(in scores[right]);
                if (prefer == 0)
                {
                    prefer = string.CompareOrdinal(KeyAt(left), KeyAt(right));
                }

                return prefer != 0 ? prefer : left.CompareTo(right);
            });
        }

        foreach (int slot in order)
        {
            LabelPoint position = role.GroupEdge ? CalculateSlotPosition(label, slots[slot]) : positions[slot];
            int outOfRoom = role.GroupEdge ? GetOutOfRoomPenalty(label, position) : penalties[slot];
            SlotScore score = role.GroupEdge
                ? CalculatePreference(label, slots[slot], preferred, role, position, outOfRoom)
                : scores[slot];
            yield return GetOrCreate(label, textKey, slots[slot], created, preferred, score.Reach, score.LineFallback > 0, score.LineFallback < 0, role.DirectionOverRoom, position, outOfRoom);
        }
    }

    internal static LabelCandidate CreateDefaultCandidate(LayoutLabel label) => CreateCandidate(label, BuildTextKey(label), label.DefaultPosition, 0, 0, 1);

    internal static bool FitsAlongSegment(LayoutLabel label, double shift) =>
        FitsAlongSegment((label.DefaultPosition - label.Origin).Dot(label.Along),
            ((label.Length - label.Width) * 0.5) - (label.Height * LabelLayoutConfig.SegmentEndGapHeightFactor), shift);

    private static bool FitsAlongSegment(double defaultAlong, double maxShift, double shift) =>
        Math.Abs(defaultAlong + shift) <= maxShift + LabelLayoutConfig.GeometryTolerance;

    internal static LabelCandidate RebaseCandidate(LayoutLabel label, LabelCandidate candidate, LabelPoint position) =>
        CreateCandidate(label, BuildTextKey(label), position, candidate.Row, candidate.Step, candidate.Side,
            outOfRoom: GetOutOfRoomPenalty(label, position), reach: candidate.Reach, candidateKey: candidate.CandidateKey) with
        {
            AgainstPreferred = candidate.AgainstPreferred,
            IsLineFallback = candidate.IsLineFallback,
            IsPrimaryLine = candidate.IsPrimaryLine,
            DirectionOverRoom = candidate.DirectionOverRoom,
        };

    internal static LabelCandidate CreateColumnCandidate(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        LabelPoint position = label.DefaultPosition
            + (label.Along * shift)
            + (label.Normal * (locked.Side * LabelLayoutConfig.CalculateRowOffset(row, label.Height, label.RowPitch)));
        int sign = shift < -LabelLayoutConfig.GeometryTolerance ? -1 : Math.Abs(shift) <= LabelLayoutConfig.GeometryTolerance ? 0 : 1;
        return CreateCandidate(
            label,
            BuildTextKey(label),
            position,
            row,
            locked.Step,
            locked.Side,
            sign,
            AlongDirection.None,
            GetOutOfRoomPenalty(label, position));
    }

    internal static IEnumerable<LabelCandidate> EnumerateHerringboneCandidates(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        yield return CreateColumnCandidate(label, locked, row, shift);

        double pitch = label.AlongPitch;
        double positive = shift + pitch;
        double negative = shift - pitch;
        bool preferPositive = CalculateAlongFromOrigin(label, positive) <= CalculateAlongFromOrigin(label, negative);
        yield return CreateColumnCandidate(label, locked, row, preferPositive ? positive : negative);
        yield return CreateColumnCandidate(label, locked, row, preferPositive ? negative : positive);
    }

    private static double CalculateAlongFromOrigin(LayoutLabel label, double alongShift) =>
        Math.Abs(RoundPreference((label.DefaultPosition - label.Origin).Dot(label.Along)) + alongShift);

    internal static int ComparePreference(LabelCandidate left, LabelCandidate right)
    {
        SlotScore l = CalculatePreference(left), r = CalculatePreference(right);
        int prefer = l.CompareTo(r);
        return prefer != 0 ? prefer : string.CompareOrdinal(l.Key, r.Key);
    }

    private static SlotScore CalculatePreference(LabelCandidate candidate) =>
        SlotScore.Create(candidate.Side, candidate.Row, candidate.Step, candidate.Reach, candidate.AgainstPreferred, candidate.OutOfRoom, candidate.DistanceFromDefault, candidate.LeaderLength, candidate.AlongShift, candidate.CandidateKey, candidate.IsLineFallback, candidate.IsPrimaryLine, directionOverRoom: candidate.DirectionOverRoom);

    private static void CollectCandidateSlots(List<Slot> slots, LayoutLabel label, LabelRole role)
    {
        if (role.Kind == LabelKind.Fit)
        {
            slots.Add(new Slot(0, 0, 0, 1));
            double endGap = label.Height * LabelLayoutConfig.SegmentEndGapHeightFactor;
            double maxShift = ((label.Length - label.Width) * 0.5) - endGap;
            double defaultAlong = (label.DefaultPosition - label.Origin).Dot(label.Along);
            int lastNegative = 0, lastPositive = 0;
            for (int step = 1; step <= LabelLayoutConfig.MaxAlongSteps; step++)
            {
                double shift = LabelLayoutConfig.CalculateAlongOffset(step, label.Width, label.AlongPitch);
                if (FitsAlongSegment(defaultAlong, maxShift, -shift))
                {
                    slots.Add(new Slot(0, step, -1, 1));
                    lastNegative = step;
                }
                if (FitsAlongSegment(defaultAlong, maxShift, shift))
                {
                    slots.Add(new Slot(0, step, 1, 1));
                    lastPositive = step;
                }
            }

            // The first fixed step can overshoot a short segment: slide to its end before leaving the line.
            AddSegmentEndSlot(slots, label, -1, maxShift + defaultAlong, lastNegative);
            AddSegmentEndSlot(slots, label, 1, maxShift - defaultAlong, lastPositive);

            AddRaisedSlots(slots, AlongDirection.Both, 1);
            AddRaisedSlots(slots, AlongDirection.Both, -1);
            return;
        }

        if (role.GroupEdge)
        {
            CollectEdgeSlots(slots, role);
            return;
        }

        AddRowSlots(slots, role.LineDirections, 0, LabelLayoutConfig.MaxAlongSteps, 1);
        AddRaisedSlots(slots, AlongDirection.Both, 1);
        AddRaisedSlots(slots, AlongDirection.Both, -1);
    }

    private static AlongDirection Reverse(AlongDirection direction) => direction switch
    {
        AlongDirection.Positive => AlongDirection.Negative,
        AlongDirection.Negative => AlongDirection.Positive,
        _ => AlongDirection.None,
    };

    private static void AddSegmentEndSlot(List<Slot> slots, LayoutLabel label, int sign, double room, int lastStep)
    {
        // Only when not even the first step fits: more line slots on every Fit would reorder the whole MRV pass.
        if (lastStep == 0 && room > LabelLayoutConfig.GeometryTolerance)
        {
            slots.Add(new Slot(0, 1, sign, 1, sign * room));
        }
    }

    private static double GetSlotAlong(LayoutLabel label, Slot slot) =>
        double.IsNaN(slot.Along) ? slot.Sign * LabelLayoutConfig.CalculateAlongOffset(slot.Step, label.Width, label.AlongPitch) : slot.Along;

    private static void CollectEdgeSlots(List<Slot> slots, LabelRole role)
    {
        AlongDirection outward = role.Preferred;
        if (role.LineDirections != AlongDirection.None)
        {
            AddRowSlots(slots, outward, 1, LabelLayoutConfig.EdgeAlongSteps, 1);
            AddRowSlots(slots, role.LineDirections, 0, LabelLayoutConfig.EdgeLineSteps, 1);
            // Обратное направление того же ряда ближе, чем ряд 2 и выше (их строит колонка/ёлочка).
            AddRowSlots(slots, Reverse(outward), 1, LabelLayoutConfig.EdgeAlongSteps, 1);
            return;
        }

        int near = LabelLayoutConfig.EdgeNearRows;
        foreach ((int first, int last) in new[] { (1, near), (near + 1, LabelLayoutConfig.MaxRows) })
        {
            foreach (int side in new[] { 1, -1 })
            {
                for (int row = first; row <= last; row++)
                {
                    AddRowSlots(slots, outward, row, LabelLayoutConfig.EdgeAlongSteps, side);
                    // Closeness first: the reverse direction of the same row comes before the next row.
                    AddRowSlots(slots, Reverse(outward), row, LabelLayoutConfig.EdgeAlongSteps, side);
                }
            }
        }
    }

    private static void AddRaisedSlots(List<Slot> slots, AlongDirection directions, int side)
    {
        for (int row = 1; row <= LabelLayoutConfig.MaxStandaloneRows; row++)
        {
            AddRowSlots(slots, directions, row, LabelLayoutConfig.MaxAlongSteps, side);
        }
    }

    private static void AddRowSlots(List<Slot> slots, AlongDirection directions, int row, int maxStep, int side)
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

    private static LabelCandidate GetOrCreate(LayoutLabel label, string textKey, Slot slot, Dictionary<LabelSlotKey, LabelCandidate>? created, AlongDirection preferred, double reach, bool isLineFallback, bool isPrimaryLine, bool directionOverRoom, LabelPoint position, int outOfRoom)
    {
        var key = new LabelSlotKey(slot.Side, slot.Row, slot.Step, RoundPreference((position - label.DefaultPosition).Dot(label.Along)));
        if (created != null && created.TryGetValue(key, out LabelCandidate? cached))
        {
            return cached;
        }

        LabelCandidate candidate = CreateCandidate(label, textKey, position, slot.Row, slot.Step, slot.Side, slot.Sign, preferred, outOfRoom, reach, BuildCandidateKey(key)) with { IsLineFallback = isLineFallback, IsPrimaryLine = isPrimaryLine, DirectionOverRoom = label.HasRoomAlong || directionOverRoom };
        created?.Add(key, candidate);
        return candidate;
    }

    private static SlotScore CalculatePreference(LayoutLabel label, Slot slot, AlongDirection preferred, LabelRole role, LabelPoint position, int outOfRoom)
    {
        double alongShift = GetSlotAlong(label, slot);
        double rowShift = slot.Side * LabelLayoutConfig.CalculateRowOffset(slot.Row, label.Height, label.RowPitch);
        double offset = Math.Abs(rowShift);
        LabelPoint defaultOffset = label.DefaultPosition - label.Origin;
        var fromOrigin = new LabelPoint(RoundPreference(defaultOffset.X), RoundPreference(defaultOffset.Y))
            + (label.Along * alongShift) + (label.Normal * rowShift);
        bool moved = offset > LabelLayoutConfig.GeometryTolerance || Math.Abs(alongShift) > LabelLayoutConfig.GeometryTolerance;
        // Ранжирование слотов идёт по шкале 1.25·H, не по W: иначе широкие подписи раньше уходят в ряды.
        double rankAlong = double.IsNaN(slot.Along) ? slot.Sign * LabelLayoutConfig.CalculateRowOffset(slot.Step, label.Height, label.AlongPitch) : slot.Along;
        double rankFromOrigin = (new LabelPoint(RoundPreference(defaultOffset.X), RoundPreference(defaultOffset.Y)) + (label.Along * rankAlong)).Dot(label.Along);
        return SlotScore.Create(
            slot.Side,
            slot.Row,
            slot.Step,
            CalculateReachFromOrigin(label, rankFromOrigin, slot.Row),
            GetDirectionPenalty(slot.Sign, preferred),
            outOfRoom,
            LabelLayoutConfig.CalculateNormalizedDistance(alongShift, offset, label.AlongPitch, label.RowPitch),
            moved ? CalculateLeaderLength(label, fromOrigin) : 0,
            alongShift,
            null,
            role.Kind == LabelKind.RowShort && slot.Row == 0,
            role.Kind == LabelKind.LineShort && role.LineDirections == role.Directions && slot.Row == 0,
            role.DirectionFirst,
            label.HasRoomAlong || role.DirectionOverRoom);
    }

    private static double CalculateReachFromOrigin(LayoutLabel label, double along, int row)
    {
        if (!(label.RowPitch > LabelLayoutConfig.GeometryTolerance))
        {
            return 0;
        }

        return Math.Round(Math.Sqrt((along * along) + Math.Pow(LabelLayoutConfig.CalculateRowOffset(row, label.Height, label.RowPitch), 2)) / label.RowPitch, 6);
    }

    private static int GetOutOfRoomPenalty(LayoutLabel label, LabelPoint position)
    {
        if (label.StaysInRoom is not { } stays)
        {
            return 0;
        }

        return stays(GetFrameCenter(label, position)) ? 0 : 1;
    }

    private static LabelPoint GetFrameCenter(LayoutLabel label, LabelPoint position) =>
        position + (label.Along.Perp * (label.GlyphLift - label.BottomPad + (label.Height / 2)));

    private static int GetDirectionPenalty(int sign, AlongDirection preferred)
    {
        if (sign == 0 || preferred is not (AlongDirection.Negative or AlongDirection.Positive))
        {
            return 0;
        }

        return (sign < 0 ? AlongDirection.Negative : AlongDirection.Positive) == preferred ? 0 : 1;
    }

    private static string BuildCandidateKey(int side, int row, int step, double alongShift) =>
        BuildCandidateKey(new LabelSlotKey(side, row, step, RoundPreference(alongShift)));

    private static string BuildCandidateKey(LabelSlotKey key)
    {
        return $"{key.Side}:{key.Row}:{key.Step}:{key.AlongShift.ToString("G17", CultureInfo.InvariantCulture)}";
    }

    private static double RoundPreference(double value)
    {
        // World-coordinate cancellation below GeometryTolerance must not reorder symmetric slots or change their identity.
        double rounded = Math.Round(value, 9);
        return rounded == 0 ? 0 : rounded;
    }

    private static LabelPoint CalculateSlotPosition(LayoutLabel label, Slot slot)
    {
        double along = GetSlotAlong(label, slot);
        return label.DefaultPosition + (label.Along * along) + (label.Normal * (slot.Side * LabelLayoutConfig.CalculateRowOffset(slot.Row, label.Height, label.RowPitch)));
    }

    private static void CalculateLeaderShelf(LayoutLabel label, LabelPoint position, out LabelPoint elbow, out LabelPoint end)
    {
        var halfWidth = label.Along * (label.Width * 0.5);
        var left = position - halfWidth;
        var right = position + halfWidth;
        LabelPoint fromOrigin = position - label.Origin;
        bool leftNearer = RoundPreference((fromOrigin - halfWidth).Length) <= RoundPreference((fromOrigin + halfWidth).Length);
        elbow = leftNearer ? left : right;
        end = leftNearer ? right : left;
    }

    private static double CalculateLeaderLength(LayoutLabel label, LabelPoint fromOrigin)
    {
        LabelPoint halfWidth = label.Along * (label.Width * 0.5);
        return Math.Min((fromOrigin - halfWidth).Length, (fromOrigin + halfWidth).Length) + label.Width;
    }

    private static LabelCandidate CreateCandidate(LayoutLabel label, string textKey, LabelPoint position, int row, int step, int side, int sign = 0, AlongDirection preferred = AlongDirection.None, int outOfRoom = 0, double? reach = null, string? candidateKey = null)
    {
        CalculateLeaderShelf(label, position, out LabelPoint elbow, out LabelPoint end);
        var center = GetFrameCenter(label, position);
        var frame = new LabelQuad(center, label.Along, label.Width / 2, label.Height / 2);
        var displacement = position - label.DefaultPosition;
        var alongShift = RoundPreference(displacement.Dot(label.Along));
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryTolerance || Math.Abs(alongShift) > LabelLayoutConfig.GeometryTolerance;
        string key = candidateKey ?? BuildCandidateKey(side, row, step, alongShift);
        double distance = LabelLayoutConfig.CalculateNormalizedDistance(alongShift, offset, label.AlongPitch, label.RowPitch);
        return new LabelCandidate(position, frame, label.Origin, elbow, end, moved, alongShift, row, step, side, textKey, key, DistanceFromDefault: distance, AgainstPreferred: GetDirectionPenalty(sign, preferred), OutOfRoom: outOfRoom, Reach: reach ?? CalculateReachFromOrigin(label, (position - label.Origin).Dot(label.Along), row)) { DirectionOverRoom = label.HasRoomAlong };
    }

    internal static string BuildTextKey(LayoutLabel label)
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
