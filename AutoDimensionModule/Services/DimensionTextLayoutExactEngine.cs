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

/// <summary>Вход точного конвейера раскладки текста (стадии 0–3, Docs/AutoDimension-TextLayout.md).</summary>
internal sealed record DimensionTextLayoutExactInput(
    DimensionTextLayoutLine Line,
    TextOutlineSizing Sizing,
    DimensionTextLayoutOptions Options,
    IReadOnlyList<double> TextWidths,
    IReadOnlyList<PlanElementOutline> ElementObstacles,
    IReadOnlyList<PlanElementOutline> TextBoxes);

/// <summary>
/// Стадийный точный конвейер раскладки размерного текста (без Revit API, линкуется в net8-тесты):
/// 0 — классификация FIT/SHORT + пролёты; 1 — FIT-фиксация в слотах сегмента (Лемма 1);
/// 2 — ряды ёлочки пролётов (2-раскраска при |R| = 2, иначе min-cost покрытие путями, Леммы 2–3);
/// 3 — колонка лидеров (монотонная DP с минимумом-префиксом, Лемма 4). BigM за неразмещение — D8.
/// </summary>
internal sealed class DimensionTextLayoutExactEngine
{
    private readonly DimensionTextLayoutLine _line;
    private readonly TextOutlineSizing _sizing;
    private readonly DimensionTextLayoutOptions _options;
    private readonly double _height;
    private readonly double _epsilon;
    private readonly double _module;
    private readonly IReadOnlyList<double> _widths;
    private readonly ExactFrame _frame;
    private readonly PlanElementOutline[] _elementObstacles;
    private readonly PlanElementOutline[] _foreignTextBoxes;
    private readonly List<PlanElementOutline> _chainBoxes = [];
    private readonly List<SegmentPlan> _segments = [];
    private readonly List<List<SegmentPlan>> _runs = [];
    private readonly List<PoolItem> _pool = [];
    private readonly DimensionTextLayoutDecision?[] _decisions;
    private readonly int[] _rowLevels;
    private int _maxOccupiedLevel;
internal int[]? LastRunRow;

    internal DimensionTextLayoutExactEngine(DimensionTextLayoutExactInput input)
    {
        _line = input.Line;
        _sizing = input.Sizing;
        _options = input.Options;
        _height = input.Sizing.Height;
        _epsilon = input.Options.EpsilonFt;
        _module = input.Options.AlongShiftModuleMode == AlongShiftModuleMode.Fixed
            ? input.Options.AlongShiftModuleFixedFt
            : AlongModule(input.Sizing.Width, input.Line.Segments);
        _widths = input.TextWidths;
        _frame = ExactFrame.From(input.Line);
        _elementObstacles = [.. input.ElementObstacles];
        _foreignTextBoxes = [.. input.TextBoxes];
        _decisions = new DimensionTextLayoutDecision?[input.Line.Segments.Count];
        _rowLevels = [.. input.Options.PerpLevels];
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

        _ = FixFit(Enumerable.Range(0, _segments.Count).ToList());
        PlaceTerminalInlines();
        SolveRuns();
        PlaceLeaders();
        return [.. Enumerable.Range(0, _decisions.Length).Select(index => _decisions[index]!.Value)];
    }

    /// <summary>Стадия 1: FIT-фиксация в порядке segmentOrder — результат не зависит от порядка (Лемма 1).</summary>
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
            else
            {
                _pool.Add(new PoolItem(index, segment.AlongCenter));
            }
        }

        return placed;
    }

    private void PlaceTerminalInlines()
    {
        if (_options.TerminalAllowPerp)
        {
            return;
        }

        // D2: концевые SHORT получают один inline-слот v = 0 на EdgeRanks-позиции в рамках
        // своего пролёта; занят → пул лидеров.
        foreach (SegmentPlan segment in _segments)
        {
            if (!segment.IsTerminal || segment.IsFit)
            {
                continue;
            }

            int rankFromEdge = Math.Min(segment.Local + 1, segment.GroupSize - segment.Local);
            int sign = AlongSign(
                segment.SegmentIndex == 0,
                segment.SegmentIndex == _segments.Count - 1,
                segment.GroupSize,
                segment.Local,
                segment.AlongCenter,
                ChainCentre());
            double edgeRanksU = segment.AlongCenter + (sign * ((segment.GroupSize - rankFromEdge) * _module));
            TopologyPoint position = SegmentWorld(segment.SegmentIndex, segment.AlongCenter, edgeRanksU, 0);
            if (TryCandidate(position, _frame.Along, segment.Width, _height, out TextOutline outline))
            {
                _decisions[segment.SegmentIndex] = Placed(segment.SegmentIndex, position, outline, false, 1, 0);
                _chainBoxes.Add(outline.ToWorldBox());
            }
            else
            {
                _pool.Add(new PoolItem(segment.SegmentIndex, edgeRanksU));
            }
        }
    }

    private void SolveRuns()
    {
        foreach (List<SegmentPlan> run in _runs)
        {
            List<RunText> members = run
                .Where(segment => _options.TerminalAllowPerp || !segment.IsTerminal)
                .Select(segment => new RunText(
                    segment.SegmentIndex,
                    segment.AlongU,
                    segment.Width,
                    segment.AlongCenter))
                .OrderBy(static text => text.AlongU)
                .ThenBy(static text => text.SegmentIndex)
                .ToList();
            if (members.Count == 0)
            {
                continue;
            }

            if (members.Count > _options.MaxRunSize)
            {
                // Хвост (по u) — сразу в пул лидеров: поток на пролёте ограничен MaxRunSize.
                for (int i = _options.MaxRunSize; i < members.Count; i++)
                {
                    _pool.Add(new PoolItem(members[i].SegmentIndex, members[i].AlongU));
                }

                members = members.GetRange(0, _options.MaxRunSize);
            }

            SolveRun(members);
        }
    }

    private void SolveRun(List<RunText> members)
    {
        var allowedRows = new bool[members.Count][];
        for (int i = 0; i < members.Count; i++)
        {
            allowedRows[i] = new bool[_rowLevels.Length];
            for (int r = 0; r < _rowLevels.Length; r++)
            {
                allowedRows[i][r] = RowAllowed(members[i], _rowLevels[r]);
            }
        }

var solved = new RunSolution { Row = new int[members.Count] };
        for (int i = 0; i < members.Count; i++)
        {
            solved.Row[i] = -1;
        }

if (_rowLevels.Length == 2)
        {
            SolveTwoRowColoring(members, allowedRows, solved);
        }
        else
        {
            SolveRunBySearch(members, allowedRows, solved);
        }

        LastRunRow = solved.Row;
        var dbg = new System.Text.StringBuilder();
        for (int d = 0; d < members.Count; d++)
        {
            dbg.Append(d).Append(':').Append(string.Concat(allowedRows[d].Select(static a => a ? '1' : '0'))).Append(' ');
        }

LastAllowedRows = dbg.ToString();
        for (int i = 0; i < members.Count; i++)
        {
            if (solved.Row[i] < 0)
            {
                _pool.Add(new PoolItem(members[i].SegmentIndex, members[i].AlongU));
                continue;
            }

            int row = solved.Row[i];
            int level = _rowLevels[row];
            TopologyPoint position = SegmentWorld(members[i].SegmentIndex, members[i].AlongCenter, members[i].AlongU, level * _height);
            var outline = new TextOutline(position, _frame.Along, members[i].Width, _height);
            int allowedCount = allowedRows[i].Count(static allowed => allowed);
            _decisions[members[i].SegmentIndex] = Placed(
                members[i].SegmentIndex, position, outline, true, 0, allowedCount);
            _chainBoxes.Add(outline.ToWorldBox());
            _maxOccupiedLevel = Math.Max(_maxOccupiedLevel, Math.Abs(level));
        }
    }

    private void SolveTwoRowColoring(
        IReadOnlyList<RunText> members,
        IReadOnlyList<bool[]> allowedRows,
        RunSolution solved)
    {
        var active = new List<int>();
        var dropped = new bool[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            if (allowedRows[i][0] || allowedRows[i][1])
            {
                active.Add(i);
            }
            else
            {
                dropped[i] = true;
            }
        }

        if (active.All(i => allowedRows[i].Count(static allowed => allowed) == 1))
        {
            AssignFixedRows(members, allowedRows, solved.Row, active);
            return;
        }

        var removed = new bool[members.Count];
        bool[][] adjacency = IntervalGraph(members, active);
        while (TryFindTriangle(adjacency, active, removed, out int a, out int b, out int c))
        {
            removed[MostExpensiveTriangle(members, allowedRows, a, b, c)] = true;
        }

        var color = new int[members.Count];
        foreach (int start in active)
        {
            if (removed[start] || color[start] != 0)
            {
                continue;
            }

            AddComponent(members, adjacency, removed, color, start);
        }

        for (int i = 0; i < members.Count; i++)
        {
            if (!dropped[i] && !removed[i])
            {
                solved.Row[i] = color[i] - 1;
            }
        }
    }

    private static bool[][] IntervalGraph(IReadOnlyList<RunText> members, IReadOnlyList<int> active)
    {
        var adjacency = new bool[members.Count][];
        foreach (int i in active)
        {
            adjacency[i] = new bool[members.Count];
        }

        for (int x = 0; x < active.Count; x++)
        {
            for (int y = x + 1; y < active.Count; y++)
            {
                int i = active[x];
                int j = active[y];
                if (AlongIntervalsOverlap(members[i], members[j]))
                {
                    adjacency[i][j] = true;
                    adjacency[j][i] = true;
                }
            }
        }

        return adjacency;
    }

    private static bool AlongIntervalsOverlap(RunText left, RunText right)
    {
        double leftMin = left.AlongU - (left.Width / 2);
        double leftMax = left.AlongU + (left.Width / 2);
        double rightMin = right.AlongU - (right.Width / 2);
        double rightMax = right.AlongU + (right.Width / 2);
        return leftMax >= rightMin && rightMax >= leftMin;
    }

    private void AssignFixedRows(
        IReadOnlyList<RunText> members,
        IReadOnlyList<bool[]> allowedRows,
        int[] solvedRow,
        IReadOnlyList<int> active)
    {
        // Каждому тексту доступен ровно один ряд: конфликт в ряду вытесняет более дорогой текст.
        var perRow = new List<int>[] { [], [] };
        foreach (int i in active)
        {
            perRow[allowedRows[i][0] ? 0 : 1].Add(i);
        }

        foreach (int row in new[] { 0, 1 })
        {
            List<int> texts = perRow[row];
            texts.Sort(static (left, right) => left.CompareTo(right));
            var kept = new List<int>();
            foreach (int i in texts)
            {
                if (kept.Count > 0 && AlongIntervalsOverlap(members[i], members[kept[^1]]))
                {
                    int previous = kept[^1];
                    double leftCost = RowCost(members[previous], _rowLevels[row]);
                    double rightCost = RowCost(members[i], _rowLevels[row]);
                    int victim = rightCost > leftCost || (rightCost == leftCost && members[i].SegmentIndex > members[previous].SegmentIndex)
                        ? i
                        : previous;
                    kept.Remove(victim);
                    if (victim == i)
                    {
                        kept.Add(i);
                    }
                }
                else
                {
                    kept.Add(i);
                }
            }

            foreach (int i in texts)
            {
                if (kept.Contains(i))
                {
                    solvedRow[i] = row;
                }
            }
        }
    }

    private static bool TryFindTriangle(
        bool[][] adjacency,
        IReadOnlyList<int> active,
        IReadOnlyList<bool> removed,
        out int a,
        out int b,
        out int c)
    {
        a = -1;
        b = -1;
        c = -1;
        foreach (int i in active)
        {
            if (removed[i])
            {
                continue;
            }

            for (int j = 0; j < adjacency[i].Length; j++)
            {
                if (j == i || !adjacency[i][j] || removed[j])
                {
                    continue;
                }

                for (int k = j + 1; k < adjacency[i].Length; k++)
                {
                    if (k == i || !adjacency[i][k] || !adjacency[j][k] || removed[k])
                    {
                        continue;
                    }

                    a = i;
                    b = j;
                    c = k;
                    return true;
                }
            }
        }

        return false;
    }

    private int MostExpensiveTriangle(
        IReadOnlyList<RunText> members,
        IReadOnlyList<bool[]> allowedRows,
        int a,
        int b,
        int c)
    {
        int victim = a;
        double bestCost = BestRowCost(members, allowedRows, a);
        foreach (int candidate in new[] { b, c })
        {
            double cost = BestRowCost(members, allowedRows, candidate);
            if (cost > bestCost)
            {
                victim = candidate;
                bestCost = cost;
            }
        }

        return victim;
    }

    private double BestRowCost(IReadOnlyList<RunText> members, IReadOnlyList<bool[]> allowedRows, int i)
    {
        bool first = true;
        double best = 0;
        for (int r = 0; r < allowedRows[i].Length; r++)
        {
            if (!allowedRows[i][r])
            {
                continue;
            }

            double cost = RowCost(members[i], _rowLevels[r]);
            if (first || cost < best)
            {
                best = cost;
                first = false;
            }
        }

        return first ? double.PositiveInfinity : best;
    }

    private void AddComponent(
        IReadOnlyList<RunText> members,
        bool[][] adjacency,
        IReadOnlyList<bool> removed,
        int[] color,
        int start)
    {
        var component = new List<int>();
        var queue = new Queue<int>();
        color[start] = 1;
        queue.Enqueue(start);
        component.Add(start);
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            for (int v = 0; v < adjacency[u].Length; v++)
            {
                if (!adjacency[u][v] || removed[v] || color[v] != 0)
                {
                    continue;
                }

                color[v] = 3 - color[u];
                queue.Enqueue(v);
                component.Add(v);
            }
        }

        // Два переворота компоненты — выбираем дешевле по Σ cost.
        double firstCost = component.Sum(i => RowCost(members[i], _rowLevels[color[i] - 1]));
        double secondCost = component.Sum(i => RowCost(members[i], _rowLevels[2 - color[i]]));
        if (secondCost < firstCost)
        {
            foreach (int i in component)
            {
                color[i] = 3 - color[i];
            }
        }
    }

    /// <summary>
    /// Точное решение пролёта с |R| ≥ 3: ветвления и границы по текстам в порядке u.
    /// Ряд = упорядоченная подпоследовательность (интервальная структура: достаточно
    /// проверять совместимость с последним текстом ряда). Число размещённых максимизируется
    /// первым, затем Σ cost (§3.4). Лемма 3 реализуется точным поиском вместо min-cost flow
    /// (потоковая формулировка с единицами-цепями не задаёт число цепей заранее,
    /// а max-flow проталкивает лишние пути).
    /// </summary>
    private void SolveRunBySearch(IReadOnlyList<RunText> members, bool[][] allowedRows, RunSolution solved)
    {
        const long nodeLimit = 5_000_000;
        int rows = _rowLevels.Length;
        var current = new int[members.Count];
        var bestRow = new int[members.Count];
        var lastOnRow = new int[rows];
        double[] suffixMin = new double[members.Count + 1];
        var rowOrder = new int[members.Count][];
        int bestDrops = int.MaxValue;
        double bestCost = double.PositiveInfinity;
        for (int i = 0; i < members.Count; i++)
        {
            bestRow[i] = -1;
            current[i] = -1;
            var order = new List<int>();
            for (int r = 0; r < rows; r++)
            {
                if (allowedRows[i][r])
                {
                    order.Add(r);
                }
            }

            order.Sort((a, b) =>
                RowCost(members[i], _rowLevels[a]).CompareTo(RowCost(members[i], _rowLevels[b])));
            rowOrder[i] = [.. order];
        }

        for (int k = members.Count - 1; k >= 0; k--)
        {
            double min = double.PositiveInfinity;
            foreach (int r in rowOrder[k])
            {
                min = Math.Min(min, RowCost(members[k], _rowLevels[r]));
            }

            suffixMin[k] = suffixMin[k + 1] + (min < double.PositiveInfinity ? min : 0);
        }

        for (int r = 0; r < rows; r++)
        {
            lastOnRow[r] = -1;
        }

long nodes = 0;
        RecursiveSearch(0, 0, 0, 0);
        for (int i = 0; i < members.Count; i++)
        {
            solved.Row[i] = bestRow[i];
        }

        void RecursiveSearch(int i, int placed, int drops, double cost)
        {
            if (++nodes > nodeLimit)
            {
                // Защита от патологического взрыва: остаток пролёта — в пул лидеров.
                for (int k = i; k < members.Count; k++)
                {
                    current[k] = -1;
                }

                CommitBetter();
                return;
            }

            if (i == members.Count)
            {
                CommitBetter();
                return;
            }

            if (drops > bestDrops || (drops == bestDrops && cost + suffixMin[i] >= bestCost))
            {
                return;
            }

            foreach (int r in rowOrder[i])
            {
                int previous = lastOnRow[r];
                if (previous >= 0 && !Chainable(members[previous], members[i], _epsilon))
                {
                    continue;
                }

                current[i] = r;
                lastOnRow[r] = i;
                RecursiveSearch(i + 1, placed + 1, drops, cost + RowCost(members[i], _rowLevels[r]));
                lastOnRow[r] = previous;
            }

            current[i] = -1;
            RecursiveSearch(i + 1, placed, drops + 1, cost);
        }

        void CommitBetter()
        {
            int drops = 0;
            double total = 0;
            for (int k = 0; k < members.Count; k++)
            {
                if (current[k] < 0)
                {
                    drops++;
                }
                else
                {
                    total += RowCost(members[k], _rowLevels[current[k]]);
                }
            }

            if (drops < bestDrops || (drops == bestDrops && total < bestCost))
            {
                for (int k = 0; k < members.Count; k++)
                {
                    bestRow[k] = current[k];
                }

                bestDrops = drops;
                bestCost = total;
            }
        }
    }

    private double RowCost(RunText text, int level)
    {
        double alongPenalty = _module > 0 ? Math.Abs(text.AlongU - text.AlongCenter) / _module : 0;
        return (_options.PerpWeight * Math.Abs(level))
            + (_options.AlongWeight * alongPenalty)
            + _options.LeaderWeight;
    }

    private static bool Chainable(RunText left, RunText right, double epsilon) =>
        (left.AlongU + (left.Width / 2)) + epsilon <= right.AlongU - (right.Width / 2);

    private void PlaceLeaders()
    {
        List<PoolItem> pool = _pool
            .OrderBy(static item => item.AlongU)
            .ThenBy(static item => item.SegmentIndex)
            .ToList();
        if (pool.Count == 0)
        {
            return;
        }

        double cellWidth = _sizing.Width;
        double edge = _maxOccupiedLevel > 0
            ? (_maxOccupiedLevel * _height) + (_height / 2)
            : _height / 2;
        int side = SideSign();
        int cells = _options.LeaderMaxCells;
        var cellOffsets = new double[cells];
        for (int j = 0; j < cells; j++)
        {
            cellOffsets[j] = edge + (_options.LeaderColumnGap * _height)
                + (j * (_height + (_options.CellGap * _height)));
        }

        PlacedCell?[]? best = LeaderDp(pool, cellWidth, cellOffsets, side, cells);
        if (best is null)
        {
            return;
        }

        for (int i = 0; i < pool.Count; i++)
        {
            PoolItem item = pool[i];
            PlacedCell? cell = best[i];
            if (cell is null)
            {
                _decisions[item.SegmentIndex] = Missed(item.SegmentIndex, 0, _options.LeaderMaxCells);
                continue;
            }

            double v = side * (cellOffsets[cell.Value.Index] + (_height / 2));
            TopologyPoint position = SegmentWorld(item.SegmentIndex, _segments[item.SegmentIndex].AlongCenter, item.AlongU, v);
            var outline = new TextOutline(position, _frame.Along, cellWidth, _height);
            _decisions[item.SegmentIndex] = Placed(
                item.SegmentIndex, position, outline, true, 0, cell.Value.Index + 1);
        }
    }

    /// <summary>
    /// Лемма 4: монотонная DP с минимумом-префиксом O(m'·C). Текст без доступной ячейки
    /// (в т.ч. «нехватка ячеек у хвоста») — drop строкой; в конце — no-space-решения.
    /// </summary>
    private PlacedCell?[]? LeaderDp(
        IReadOnlyList<PoolItem> pool,
        double cellWidth,
        IReadOnlyList<double> cellOffsets,
        int side,
        int cells)
    {
        const double infinity = double.PositiveInfinity;
        // Столбцы 1..C; lastPlaced[i][j] — текст (1-based), занимающий ячейку j в состоянии строки i.
        var choice = new int[pool.Count + 1][];
        var dropped = new bool[pool.Count + 1];
        var lastPlaced = new int[pool.Count + 1][];
        lastPlaced[0] = new int[cells + 1];
        double[] previous = new double[cells + 1];
        for (int i = 1; i <= pool.Count; i++)
        {
            var row = new double[cells + 1];
            choice[i] = new int[cells + 1];
            lastPlaced[i] = new int[cells + 1];
            bool any = false;
            for (int j = 1; j <= cells; j++)
            {
                row[j] = infinity;
                if (!CellAllowed(pool[i - 1], cellWidth, cellOffsets[j - 1], side))
                {
                    continue;
                }

                (double best, int bestColumn) = PrefixMinimum(previous, j);
                if (bestColumn == j && lastPlaced[i - 1][j] > 0
                    && SameCellConflicts(pool, lastPlaced[i - 1][j] - 1, i - 1, cellWidth))
                {
                    (best, bestColumn) = PrefixMinimum(previous, j - 1);
                    if (bestColumn == j)
                    {
                        best = infinity;
                    }
                }

                if (best < infinity)
                {
                    row[j] = cellOffsets[j - 1] + best;
                    choice[i][j] = bestColumn;
                    lastPlaced[i][j] = i;
                    any = true;
                }
            }

            if (!any)
            {
                // Drop: состояние предыдущей строки сохраняется, монотонность по последнему
                // размещённому не нарушается.
                dropped[i] = true;
                lastPlaced[i] = lastPlaced[i - 1];
            }
            else
            {
                previous = row;
            }
        }

        int argmin = 1;
        for (int j = 2; j <= cells; j++)
        {
            if (previous[j] < previous[argmin])
            {
                argmin = j;
            }
        }

        if (previous[argmin] >= infinity)
        {
            return null;
        }

        var result = new PlacedCell?[pool.Count];
        int column = argmin;
        for (int i = pool.Count; i >= 1; i--)
        {
            if (dropped[i])
            {
                continue;
            }

            result[i - 1] = new PlacedCell(column - 1);
            column = choice[i][column];
        }

        return result;
    }

    private static (double Value, int Column) PrefixMinimum(IReadOnlyList<double> row, int upto)
    {
        double best = double.PositiveInfinity;
        int column = -1;
        for (int j = 1; j <= upto; j++)
        {
            if (row[j] < best)
            {
                best = row[j];
                column = j;
            }
        }

        return (best, column);
    }

    private static bool SameCellConflicts(
        IReadOnlyList<PoolItem> pool,
        int leftIndex,
        int rightIndex,
        double cellWidth)
    {
        double leftMin = pool[leftIndex].AlongU - (cellWidth / 2);
        double leftMax = pool[leftIndex].AlongU + (cellWidth / 2);
        double rightMin = pool[rightIndex].AlongU - (cellWidth / 2);
        double rightMax = pool[rightIndex].AlongU + (cellWidth / 2);
        return leftMax >= rightMin && rightMax >= leftMin;
    }

    private bool CellAllowed(PoolItem item, double cellWidth, double cellOffset, int side)
    {
        double v = side * (cellOffset + (_height / 2));
        TopologyPoint position = SegmentWorld(item.SegmentIndex, _segments[item.SegmentIndex].AlongCenter, item.AlongU, v);
        return IsFree(new TextOutline(position, _frame.Along, cellWidth, _height).ToWorldBox());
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

    private bool RowAllowed(RunText text, int level)
    {
        TopologyPoint position = SegmentWorld(text.SegmentIndex, text.AlongCenter, text.AlongU, level * _height);
        return IsFree(new TextOutline(position, _frame.Along, text.Width, _height).ToWorldBox());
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
            double u = segment.AlongCenter + (_options.FitSlots[k] * _module);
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
            if (TryCandidate(position, _frame.Along, segment.Width, _height, out TextOutline outline))
            {
                decision = Placed(segment.SegmentIndex, position, outline, false, attempts, 0);
                _chainBoxes.Add(outline.ToWorldBox());
                return true;
            }
        }

        decision = Missed(segment.SegmentIndex, attempts, 0);
        return false;
    }

    private bool TryCandidate(TopologyPoint position, TopologyPoint along, double width, double height, out TextOutline outline)
    {
        outline = new TextOutline(position, along, width, height);
        return IsFree(outline.ToWorldBox());
    }

    private bool IsFree(PlanElementOutline box)
    {
        foreach (PlanElementOutline element in _elementObstacles)
        {
            if (box.Intersects(element))
            {
                return false;
            }
        }

        foreach (PlanElementOutline text in _foreignTextBoxes)
        {
            if (box.Intersects(text))
            {
                return false;
            }
        }

        foreach (PlanElementOutline chain in _chainBoxes)
        {
            if (box.Intersects(chain))
            {
                return false;
            }
        }

        return true;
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
                segment.Center);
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
                        alongU = plan.AlongCenter + (sign * ((size - rankFromEdge) * _module));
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
                        alongU = runMid + (sign * ((size - rankFromEdge) * _module));
                    }
                }

                plans[index] = plan with
                {
                    InRun = true,
                    RunId = runId,
                    Local = local,
                    GroupSize = size,
                    AlongU = alongU,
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

    private static double AlongModule(double referenceWidth, IReadOnlyList<DimensionTextLayoutSegment> segments)
    {
        int count = segments.Count;
        if (count == 0)
        {
            return 0;
        }

        double totalLength = 0;
        foreach (DimensionTextLayoutSegment segment in segments)
        {
            totalLength += segment.Length;
        }

        double module = (referenceWidth + (totalLength / count)) / 4;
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

    internal string? LastAllowedRows;

    internal string[] DebugStates()
    {
        var lines = new List<string>();
        foreach (PlanElementOutline b in _chainBoxes)
        {
            lines.Add($"chainbox [{b.Min.X:F2},{b.Max.X:F2}]x[{b.Min.Y:F2},{b.Max.Y:F2}]");
        }

        foreach (PoolItem p in _pool)
        {
            lines.Add($"pool seg{p.SegmentIndex} u={p.AlongU:F2}");
        }

        return [.. lines];
    }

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
        TopologyPoint Center);

    private readonly record struct RunText(int SegmentIndex, double AlongU, double Width, double AlongCenter);

    private readonly record struct PoolItem(int SegmentIndex, double AlongU);

    private readonly record struct PlacedCell(int Index);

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

    private sealed class RunSolution
    {
        internal int[] Row = [];
    }
}
