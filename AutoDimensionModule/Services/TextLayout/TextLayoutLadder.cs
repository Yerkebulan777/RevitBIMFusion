using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class TextLayoutLadder
{
    internal static void Apply(TextLayoutContext ctx)
    {
        List<SegmentPlan> pending = ctx.Segments
            .Where(segment => ctx.Decisions[segment.SegmentIndex] is null)
            .OrderBy(static segment => segment.AlongU)
            .ThenBy(static segment => segment.SegmentIndex)
            .ToList();
        if (pending.Count == 0)
        {
            return;
        }

        int[] lastOnRow = Filled(ctx.RowLevels.Length, -1);
        int[] lastOnCell = Filled(ctx.Options.LeaderMaxCells, -1);

        int cachedLeaderEdgeLevel = -1;
        double[] leaderCellOffsets = CellOffsets(ctx, ctx.Options.LeaderMaxCells);

        foreach (SegmentPlan segment in pending)
        {
            if (ctx.MaxOccupiedLevel != cachedLeaderEdgeLevel)
            {
                leaderCellOffsets = CellOffsets(ctx, ctx.Options.LeaderMaxCells);
                cachedLeaderEdgeLevel = ctx.MaxOccupiedLevel;
            }

            PlaceSegment(ctx, segment, lastOnRow, lastOnCell, leaderCellOffsets);
        }
    }

    private static void PlaceSegment(
        TextLayoutContext ctx,
        SegmentPlan segment,
        int[] lastOnRow,
        int[] lastOnCell,
        double[] leaderCellOffsets)
    {
        if (segment.IsFit)
        {
            PlaceLeader(ctx, segment, lastOnCell, leaderCellOffsets, ctx.Sizing.Width, segment.AlongCenter);
            return;
        }

        if (!segment.IsTerminal || ctx.Options.TerminalAllowPerp)
        {
            int allowedRows = CountFreeRows(ctx, segment);
            foreach (int rowIndex in ctx.RowOrderByPerp)
            {
                int level = ctx.RowLevels[rowIndex];
                if (!TryRow(ctx, segment, rowIndex, lastOnRow, out TextOutline rowOutline))
                {
                    continue;
                }

                lastOnRow[rowIndex] = segment.SegmentIndex;
                ctx.MaxOccupiedLevel = Math.Max(ctx.MaxOccupiedLevel, Math.Abs(level));
                TextLayoutCollisions.TrackLeader(ctx, segment.SegmentIndex, rowOutline.Center);
                ctx.Decisions[segment.SegmentIndex] = TextLayoutDecision.Placed(
                    segment.SegmentIndex,
                    rowOutline.Center,
                    rowOutline,
                    true,
                    0,
                    allowedRows);
                ctx.CollisionIndex.Add(rowOutline.ToWorldBox());
                return;
            }
        }

        PlaceLeader(ctx, segment, lastOnCell, leaderCellOffsets, segment.Width, segment.AlongU);
    }

    private static void PlaceLeader(
        TextLayoutContext ctx,
        SegmentPlan segment,
        int[] lastOnCell,
        double[] cellOffsets,
        double cellWidth,
        double alongU)
    {
        int side = ctx.SideSign();
        for (int j = 0; j < cellOffsets.Length; j++)
        {
            if (!TryLeaderCell(
                ctx, segment, alongU, cellWidth, cellOffsets[j], side, j, lastOnCell,
                out XYZ position, out TextOutline outline))
            {
                continue;
            }

            lastOnCell[j] = segment.SegmentIndex;
            TextLayoutCollisions.TrackLeader(ctx, segment.SegmentIndex, position);
            ctx.Decisions[segment.SegmentIndex] = TextLayoutDecision.Placed(
                segment.SegmentIndex, position, outline, true, 0, j + 1);
            return;
        }

        ctx.Decisions[segment.SegmentIndex] = TextLayoutDecision.Missed(
            segment.SegmentIndex, 0, cellOffsets.Length);
    }

    private static double[] CellOffsets(TextLayoutContext ctx, int cells)
    {
        double edge = ctx.MaxOccupiedLevel > 0
            ? (ctx.MaxOccupiedLevel * ctx.Height) + (ctx.Height / 2)
            : ctx.Height / 2;
        var cellOffsets = new double[cells];
        for (int j = 0; j < cells; j++)
        {
            cellOffsets[j] = edge + (ctx.Options.LeaderColumnGap * ctx.Height)
                + (j * (ctx.Height + (ctx.Options.CellGap * ctx.Height)));
        }

        return cellOffsets;
    }

    private static int CountFreeRows(TextLayoutContext ctx, SegmentPlan segment) =>
        ctx.RowOrderByPerp.Count(rowIndex => RowIsFree(ctx, segment, rowIndex));

    private static bool RowIsFree(TextLayoutContext ctx, SegmentPlan segment, int rowIndex)
    {
        int level = ctx.RowLevels[rowIndex];
        XYZ position = ctx.World(segment.SegmentIndex, segment.AlongCenter, segment.AlongU, level * ctx.Height);
        return TextLayoutCollisions.TryCandidate(ctx, position, segment.Width, out _)
            && TextLayoutCollisions.LeaderIsFree(ctx, segment.SegmentIndex, position);
    }

    private static bool TryRow(
        TextLayoutContext ctx,
        SegmentPlan segment,
        int rowIndex,
        int[] lastOnRow,
        out TextOutline outline)
    {
        outline = new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0);
        int previousIndex = lastOnRow[rowIndex];
        if (previousIndex >= 0)
        {
            SegmentPlan previous = ctx.Segments[previousIndex];
            if (!ctx.Chainable(previous.AlongU, previous.Width, segment.AlongU, segment.Width))
            {
                return false;
            }
        }

        int level = ctx.RowLevels[rowIndex];
        XYZ position = ctx.World(segment.SegmentIndex, segment.AlongCenter, segment.AlongU, level * ctx.Height);
        return TextLayoutCollisions.TryCandidate(ctx, position, segment.Width, out outline)
            && TextLayoutCollisions.LeaderIsFree(ctx, segment.SegmentIndex, position);
    }

    private static bool TryLeaderCell(
        TextLayoutContext ctx,
        SegmentPlan segment,
        double alongU,
        double cellWidth,
        double cellOffset,
        int side,
        int cellIndex,
        int[] lastOnCell,
        out XYZ position,
        out TextOutline outline)
    {
        position = XYZ.Zero;
        outline = new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0);
        int previousIndex = lastOnCell[cellIndex];
        if (previousIndex >= 0)
        {
            SegmentPlan previous = ctx.Segments[previousIndex];
            if (AlongIntervalIndex.CenterIntervalsOverlap(previous.AlongU, cellWidth, alongU, cellWidth))
            {
                return false;
            }
        }

        double v = side * (cellOffset + (ctx.Height / 2));
        position = ctx.World(segment.SegmentIndex, segment.AlongCenter, alongU, v);
        return TextLayoutCollisions.TryCandidate(ctx, position, cellWidth, out outline)
            && TextLayoutCollisions.LeaderIsFree(ctx, segment.SegmentIndex, position);
    }

    private static int[] Filled(int length, int value)
    {
        var array = new int[length];
        for (int i = 0; i < length; i++)
        {
            array[i] = value;
        }

        return array;
    }
}
