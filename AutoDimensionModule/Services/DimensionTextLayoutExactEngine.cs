using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum DimensionTextChainKind
{
    Perimeter,
    Room,
}

internal readonly record struct DimensionTextLayoutSegment(int Index, double Length, TopologyPoint Center);

internal readonly record struct DimensionTextLayoutLine(TopologyPoint Along, TopologyPoint Perpendicular, DimensionTextChainKind Kind, IReadOnlyList<DimensionTextLayoutSegment> Segments);

internal readonly record struct DimensionTextLayoutDecision(int SegmentIndex, bool IsPlaced, TopologyPoint Position, TextOutline Outline, bool RequiresLeader, int ParallelAttempts, int PerpendicularAttempts);

/// <summary>Вход конвейера раскладки текста (стадии 0–2, Docs/AutoDimension-TextLayout.md).</summary>
internal sealed record DimensionTextLayoutExactInput(
    DimensionTextLayoutLine Line,
    TextOutlineSizing Sizing,
    DimensionTextLayoutOptions Options,
    IReadOnlyList<double> TextWidths,
    IReadOnlyList<PlanElementOutline> ElementObstacles,
    IReadOnlyList<PlanElementOutline> TextBoxes);

/// <summary>Раскладка размерного текста без Revit API (net8-тесты). См. Docs/AutoDimension-TextLayout.md.</summary>
internal sealed class DimensionTextLayoutExactEngine
{
    private readonly DimensionTextLayoutLine _line;
    private readonly TextOutlineSizing _sizing;
    private readonly DimensionTextLayoutOptions _options;
    private readonly double _height;
    private readonly double _epsilon;
    private readonly IReadOnlyList<double> _widths;
    private readonly ExactFrame _frame;
    private readonly AlongIntervalIndex _collisionIndex;
    private readonly List<SegmentPlan> _segments = [];
    private readonly List<List<SegmentPlan>> _runs = [];
    private readonly DimensionTextLayoutDecision?[] _decisions;
    private readonly int[] _rowLevels;
    private readonly int[] _rowOrderByPerp;
    private int _maxOccupiedLevel;

    internal DimensionTextLayoutExactEngine(DimensionTextLayoutExactInput input)
    {
        _line = input.Line;
        _sizing = input.Sizing;
        _options = input.Options;
        _height = input.Sizing.Height;
        _epsilon = input.Options.EpsilonFt;
        _widths = input.TextWidths;
        _frame = ExactFrame.From(input.Line);
        var obstacles = new List<PlanElementOutline>(input.ElementObstacles.Count + input.TextBoxes.Count);
        obstacles.AddRange(input.ElementObstacles);
        obstacles.AddRange(input.TextBoxes);
        _collisionIndex = new AlongIntervalIndex(_frame.Along, obstacles);
        _decisions = new DimensionTextLayoutDecision?[input.Line.Segments.Count];
        _rowLevels = [.. input.Options.PerpLevels];
        _rowOrderByPerp = [.. Enumerable.Range(0, _rowLevels.Length)
            .OrderBy(i => Math.Abs(_rowLevels[i]))
            .ThenBy(i => i)];
        PrepareSegments();
    }

    internal static IReadOnlyList<DimensionTextLayoutDecision> Plan(DimensionTextLayoutExactInput input) =>
        new DimensionTextLayoutExactEngine(input).Run();

    internal IReadOnlyList<DimensionTextLayoutDecision> Run()
    {
        if (_segments.Count == 0)
        {
            return [];
        }

        FixFitAll();
        PlaceTerminalInlines();
        PlaceViaLadder();
        var results = new DimensionTextLayoutDecision[_decisions.Length];
        for (int i = 0; i < _decisions.Length; i++)
        {
            results[i] = _decisions[i]!.Value;
        }

        return results;
    }

    internal IReadOnlyList<DimensionTextLayoutDecision> FixFit(IReadOnlyList<int> segmentOrder)
    {
        var placed = new List<DimensionTextLayoutDecision>();
        foreach (int index in segmentOrder)
        {
            SegmentPlan segment = _segments[index];
            if (!segment.IsFit)
            {
                continue;
            }

            if (TryFitSlot(index, out DimensionTextLayoutDecision decision))
            {
                _decisions[index] = decision;
                placed.Add(decision);
            }
            else if (_options.FitObstaclePolicy == FitObstaclePolicy.Reset)
            {
                _decisions[index] = decision;
            }
        }

        return placed;
    }

    private void FixFitAll()
    {
        for (int i = 0; i < _segments.Count; i++)
        {
            SegmentPlan segment = _segments[i];
            if (!segment.IsFit)
            {
                continue;
            }

            if (TryFitSlot(i, out DimensionTextLayoutDecision decision))
            {
                _decisions[i] = decision;
            }
            else if (_options.FitObstaclePolicy == FitObstaclePolicy.Reset)
            {
                _decisions[i] = decision;
            }
        }
    }

    private void PlaceTerminalInlines()
    {
        if (_options.TerminalAllowPerp)
        {
            return;
        }

        foreach (SegmentPlan segment in _segments)
        {
            if (!segment.IsTerminal || segment.IsFit)
            {
                continue;
            }

            double edgeRanksU = EdgeRanksAlongU(segment);
            TopologyPoint position = SegmentWorld(segment.SegmentIndex, segment.AlongCenter, edgeRanksU, 0);
            if (TryCandidate(position, segment.Width, out TextOutline outline))
            {
                _decisions[segment.SegmentIndex] = Placed(segment.SegmentIndex, position, outline, false, 1, 0);
                TrackChainBox(outline.ToWorldBox());
            }
        }
    }

    private void PlaceViaLadder()
    {
        List<SegmentPlan> pending = _segments
            .Where(segment => _decisions[segment.SegmentIndex] is null)
            .OrderBy(static segment => segment.AlongU)
            .ThenBy(static segment => segment.SegmentIndex)
            .ToList();
        if (pending.Count == 0)
        {
            return;
        }

        var lastOnRow = new int[_rowLevels.Length];
        for (int i = 0; i < lastOnRow.Length; i++)
        {
            lastOnRow[i] = -1;
        }

        var lastOnCell = new int[_options.LeaderMaxCells];
        for (int i = 0; i < lastOnCell.Length; i++)
        {
            lastOnCell[i] = -1;
        }

        int cachedLeaderEdgeLevel = -1;
        double[] leaderCellOffsets = BuildLeaderCellOffsets(_options.LeaderMaxCells);

        foreach (SegmentPlan segment in pending)
        {
            if (_maxOccupiedLevel != cachedLeaderEdgeLevel)
            {
                leaderCellOffsets = BuildLeaderCellOffsets(_options.LeaderMaxCells);
                cachedLeaderEdgeLevel = _maxOccupiedLevel;
            }

            PlaceSegmentViaLadder(segment, lastOnRow, lastOnCell, leaderCellOffsets);
        }
    }

    private void PlaceSegmentViaLadder(
        SegmentPlan segment,
        int[] lastOnRow,
        int[] lastOnCell,
        double[] leaderCellOffsets)
    {
        if (segment.IsFit)
        {
            PlaceLeaderViaLadder(segment, lastOnCell, leaderCellOffsets, _sizing.Width, segment.AlongCenter);
            return;
        }

        if (RunRowsAllowed(segment) && (!segment.IsTerminal || _options.TerminalAllowPerp))
        {
            int allowedRows = CountFreeRows(segment);
            foreach (int rowIndex in _rowOrderByPerp)
            {
                int level = _rowLevels[rowIndex];
                if (!TryRowPlacement(segment, rowIndex, lastOnRow, out TextOutline rowOutline))
                {
                    continue;
                }

                lastOnRow[rowIndex] = segment.SegmentIndex;
                _maxOccupiedLevel = Math.Max(_maxOccupiedLevel, Math.Abs(level));
                _decisions[segment.SegmentIndex] = Placed(
                    segment.SegmentIndex,
                    rowOutline.Center,
                    rowOutline,
                    true,
                    0,
                    allowedRows);
                TrackChainBox(rowOutline.ToWorldBox());
                return;
            }
        }

        PlaceLeaderViaLadder(segment, lastOnCell, leaderCellOffsets, segment.Width, segment.AlongU);
    }

    private void PlaceLeaderViaLadder(
        SegmentPlan segment,
        int[] lastOnCell,
        double[] cellOffsets,
        double cellWidth,
        double alongU)
    {
        int side = SideSign();
        for (int j = 0; j < cellOffsets.Length; j++)
        {
            if (!TryLeaderCell(segment, alongU, cellWidth, cellOffsets[j], side, j, lastOnCell, out TopologyPoint position, out TextOutline outline))
            {
                continue;
            }

            lastOnCell[j] = segment.SegmentIndex;
            _decisions[segment.SegmentIndex] = Placed(
                segment.SegmentIndex, position, outline, true, 0, j + 1);
            return;
        }

        _decisions[segment.SegmentIndex] = Missed(segment.SegmentIndex, 0, cellOffsets.Length);
    }

    private double[] BuildLeaderCellOffsets(int cells)
    {
        double edge = _maxOccupiedLevel > 0
            ? (_maxOccupiedLevel * _height) + (_height / 2)
            : _height / 2;
        var cellOffsets = new double[cells];
        for (int j = 0; j < cells; j++)
        {
            cellOffsets[j] = edge + (_options.LeaderColumnGap * _height)
                + (j * (_height + (_options.CellGap * _height)));
        }

        return cellOffsets;
    }

    private int CountFreeRows(SegmentPlan segment)
    {
        int count = 0;
        foreach (int rowIndex in _rowOrderByPerp)
        {
            if (RowIsFree(segment, rowIndex))
            {
                count++;
            }
        }

        return count;
    }

    private bool RunRowsAllowed(SegmentPlan segment) =>
        !segment.InRun || segment.RunRowRank < _options.MaxRunSize;

    private bool RowIsFree(SegmentPlan segment, int rowIndex)
    {
        int level = _rowLevels[rowIndex];
        TopologyPoint position = SegmentWorld(segment.SegmentIndex, segment.AlongCenter, segment.AlongU, level * _height);
        return IsFree(new TextOutline(position, _frame.Along, segment.Width, _height).ToWorldBox());
    }

    private bool TryRowPlacement(SegmentPlan segment, int rowIndex, int[] lastOnRow, out TextOutline outline)
    {
        outline = default;
        int previousIndex = lastOnRow[rowIndex];
        if (previousIndex >= 0)
        {
            SegmentPlan previous = _segments[previousIndex];
            if (!Chainable(previous.AlongU, previous.Width, segment.AlongU, segment.Width))
            {
                return false;
            }
        }

        int level = _rowLevels[rowIndex];
        TopologyPoint position = SegmentWorld(segment.SegmentIndex, segment.AlongCenter, segment.AlongU, level * _height);
        return TryCandidate(position, segment.Width, out outline);
    }

    private bool TryLeaderCell(
        SegmentPlan segment,
        double alongU,
        double cellWidth,
        double cellOffset,
        int side,
        int cellIndex,
        int[] lastOnCell,
        out TopologyPoint position,
        out TextOutline outline)
    {
        position = default;
        outline = default;
        int previousIndex = lastOnCell[cellIndex];
        if (previousIndex >= 0)
        {
            SegmentPlan previous = _segments[previousIndex];
            if (AlongIntervalIndex.CenterIntervalsOverlap(previous.AlongU, cellWidth, alongU, cellWidth))
            {
                return false;
            }
        }

        double v = side * (cellOffset + (_height / 2));
        position = SegmentWorld(segment.SegmentIndex, segment.AlongCenter, alongU, v);
        outline = new TextOutline(position, _frame.Along, cellWidth, _height);
        return IsFree(outline.ToWorldBox());
    }

    private bool Chainable(double leftU, double leftWidth, double rightU, double rightWidth)
    {
        double halfLeft = leftWidth / 2;
        double halfRight = rightWidth / 2;
        return (leftU + halfLeft) + _epsilon <= rightU - halfRight;
    }

    private int SideSign()
    {
        return _options.LeaderSide switch
        {
            LeaderSide.Outward => _line.Kind == DimensionTextChainKind.Perimeter ? 1 : -1,
            LeaderSide.Inward => _line.Kind == DimensionTextChainKind.Perimeter ? -1 : 1,
            _ => 1,
        };
    }

    private bool TryFitSlot(int index, out DimensionTextLayoutDecision decision)
    {
        SegmentPlan segment = _segments[index];
        double halfWidth = segment.Width / 2;
        double left = segment.AlongCenter - (segment.Length / 2) + halfWidth + _epsilon;
        double right = segment.AlongCenter + (segment.Length / 2) - halfWidth - _epsilon;
        var slots = new List<FitSlot>();
        for (int k = 0; k < _options.FitSlots.Count; k++)
        {
            double u = segment.AlongCenter + (_options.FitSlots[k] * segment.Module);
            if (u >= left && u <= right)
            {
                slots.Add(new FitSlot(u, k));
            }
        }

        double center = segment.AlongCenter;
        slots.Sort((a, b) =>
        {
            int byDistance = Math.Abs(a.U - center).CompareTo(Math.Abs(b.U - center));
            return byDistance != 0 ? byDistance : a.Order.CompareTo(b.Order);
        });

        int attempts = 0;
        foreach (FitSlot slot in slots)
        {
            attempts++;
            TopologyPoint position = SegmentWorld(segment.SegmentIndex, segment.AlongCenter, slot.U, 0);
            if (TryCandidate(position, segment.Width, out TextOutline outline))
            {
                decision = Placed(segment.SegmentIndex, position, outline, false, attempts, 0);
                TrackChainBox(outline.ToWorldBox());
                return true;
            }
        }

        decision = Missed(segment.SegmentIndex, attempts, 0);
        return false;
    }

    private bool TryCandidate(TopologyPoint position, double width, out TextOutline outline)
    {
        outline = new TextOutline(position, _frame.Along, width, _height);
        return IsFree(outline.ToWorldBox());
    }

    private bool IsFree(PlanElementOutline box) => !_collisionIndex.AnyIntersects(box);

    private void TrackChainBox(PlanElementOutline box) => _collisionIndex.Add(box);

    private double EdgeRanksAlongU(SegmentPlan segment)
    {
        int rankFromEdge = Math.Min(segment.Local + 1, segment.GroupSize - segment.Local);
        int sign = AlongSign(
            segment.SegmentIndex == 0,
            segment.SegmentIndex == _segments.Count - 1,
            segment.GroupSize,
            segment.Local,
            segment.AlongCenter,
            ChainCentre());
        return segment.AlongCenter + (sign * ((segment.GroupSize - rankFromEdge) * segment.Module));
    }

    private TopologyPoint SegmentWorld(int index, double alongCenter, double u, double v)
    {
        TopologyPoint center = _line.Segments[index].Center;
        return center + (_frame.Along * (u - alongCenter)) + (_frame.Perpendicular * v);
    }

    private void PrepareSegments()
    {
        int count = _line.Segments.Count;
        if (count == 0)
        {
            return;
        }

        double chainCentre = ChainCentre();
        var plans = new SegmentPlan[count];
        for (int i = 0; i < count; i++)
        {
            DimensionTextLayoutSegment segment = _line.Segments[i];
            plans[i] = new SegmentPlan(
                i,
                LengthIsFit(segment, Width(i)),
                Width(i),
                segment.Length,
                _frame.Project(segment.Center),
                i == 0 || i == count - 1,
                false,
                -1,
                0,
                0,
                0,
                AlongModule(_sizing.Width, segment.Length),
                -1);
        }

        int runId = 0;
        for (int i = 0; i < count;)
        {
            if (plans[i].IsFit)
            {
                i++;
                continue;
            }

            int start = i;
            int size = 0;
            while (i < count && !plans[i].IsFit)
            {
                size++;
                i++;
            }

            double runMid = (_frame.Project(_line.Segments[start].Center)
                + _frame.Project(_line.Segments[start + size - 1].Center)) / 2;
            double groupLength = 0;
            for (int local = 0; local < size; local++)
            {
                groupLength += plans[start + local].Length;
            }

            double module = AlongModule(_sizing.Width, groupLength / size);
            for (int local = 0; local < size; local++)
            {
                int index = start + local;
                SegmentPlan plan = plans[index];
                double alongU = plan.AlongCenter;
                if (_options.RowAlongRule != RowAlongRule.SegmentCenter)
                {
                    int rankFromEdge = Math.Min(local + 1, size - local);
                    if (_options.RowAlongRule == RowAlongRule.EdgeRanks)
                    {
                        int sign = AlongSign(
                            index == 0,
                            index == count - 1,
                            size,
                            local,
                            _frame.Project(_line.Segments[index].Center),
                            chainCentre);
                        alongU = plan.AlongCenter + (sign * ((size - rankFromEdge) * module));
                    }
                    else
                    {
                        int sign = AlongSign(
                            index == 0,
                            index == count - 1,
                            size,
                            local,
                            _frame.Project(_line.Segments[index].Center),
                            runMid);
                        alongU = runMid + (sign * ((size - rankFromEdge) * module));
                    }
                }

                plans[index] = plan with
                {
                    InRun = true,
                    RunId = runId,
                    Local = local,
                    GroupSize = size,
                    AlongU = alongU,
                    Module = module,
                };
            }

            runId++;
        }

        for (int i = 0; i < count; i++)
        {
            _segments.Add(plans[i]);
            if (plans[i].InRun)
            {
                while (_runs.Count <= plans[i].RunId)
                {
                    _runs.Add([]);
                }

                _runs[plans[i].RunId].Add(plans[i]);
            }
        }

        AssignRunRowRanks();
    }

    private void AssignRunRowRanks()
    {
        foreach (List<SegmentPlan> run in _runs)
        {
            List<SegmentPlan> members = run
                .Where(member => _options.TerminalAllowPerp || !member.IsTerminal)
                .OrderBy(static member => member.AlongU)
                .ThenBy(static member => member.SegmentIndex)
                .ToList();
            for (int rank = 0; rank < members.Count; rank++)
            {
                int index = members[rank].SegmentIndex;
                _segments[index] = _segments[index] with { RunRowRank = rank };
            }
        }
    }

    private bool LengthIsFit(DimensionTextLayoutSegment segment, double width) =>
        segment.Length >= width + (2 * _epsilon);

    private static int AlongSign(
        bool isChainFirst,
        bool isChainLast,
        int groupSize,
        int local,
        double projection,
        double chainCentre)
    {
        if (isChainFirst || isChainLast)
        {
            return isChainFirst && !isChainLast ? -1 : 1;
        }

        if (groupSize % 2 == 1 && local == groupSize / 2)
        {
            return projection < chainCentre ? -1 : 1;
        }

        return local < groupSize / 2 ? -1 : 1;
    }

    private double Width(int index)
    {
        double width = _widths.Count > index ? _widths[index] : 0;
        return width > 0 ? width : _sizing.Width;
    }

    private double ChainCentre() =>
        (_frame.Project(_line.Segments[0].Center) + _frame.Project(_line.Segments[^1].Center)) / 2;

    private static double AlongModule(double referenceWidth, double averageLength)
    {
        double module = (referenceWidth + averageLength) / 3;
        return Math.Min(module, referenceWidth);
    }

    private static DimensionTextLayoutDecision Placed(
        int segmentIndex,
        TopologyPoint position,
        TextOutline outline,
        bool requiresLeader,
        int parallelAttempts,
        int perpendicularAttempts) =>
        new(segmentIndex, true, position, outline, requiresLeader, parallelAttempts, perpendicularAttempts);

    private static DimensionTextLayoutDecision Missed(int segmentIndex, int parallelAttempts, int perpendicularAttempts) =>
        new(segmentIndex, false, default, default, false, parallelAttempts, perpendicularAttempts);

    private readonly record struct FitSlot(double U, int Order);

    private readonly record struct SegmentPlan(
        int SegmentIndex,
        bool IsFit,
        double Width,
        double Length,
        double AlongCenter,
        bool IsTerminal,
        bool InRun,
        int RunId,
        int Local,
        int GroupSize,
        double AlongU,
        double Module,
        int RunRowRank);

    private readonly record struct ExactFrame(TopologyPoint Along, TopologyPoint Perpendicular)
    {
        internal static ExactFrame From(DimensionTextLayoutLine line)
        {
            TopologyPoint along = Canonical(line.Along);
            TopologyPoint perpendicular = line.Perpendicular.IsZeroLength()
                ? new TopologyPoint(-along.Y, along.X)
                : line.Perpendicular.Normalize();
            return new ExactFrame(along, perpendicular);
        }

        internal double Project(TopologyPoint point) => point.Dot(Along);

        private static TopologyPoint Canonical(TopologyPoint along)
        {
            TopologyPoint unit = along.IsZeroLength() ? new TopologyPoint(1, 0) : along.Normalize();
            return unit.X < 0 || (Math.Abs(unit.X) < 1e-9 && unit.Y < 0) ? unit.Negate() : unit;
        }
    }
}
