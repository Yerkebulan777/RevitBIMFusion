using AutoDimensionModule.Core;
using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal sealed class TextLayoutContext
{
    internal TextLayoutContext(TextLayoutInput input)
    {
        Line = input.Line;
        Sizing = input.Sizing;
        Options = input.Options;
        Height = input.Sizing.Height;
        Epsilon = input.Options.EpsilonFt;
        Widths = input.TextWidths;
        Frame = TextLayoutFrame.From(input.Line);
        List<PlanElementOutline> obstacles = [.. input.ElementObstacles, .. input.TextBoxes];
        CollisionIndex = new AlongIntervalIndex(Frame.Along, obstacles);
        Leaders.AddRange(input.LeaderObstacles);
        Decisions = new TextLayoutDecision?[input.Line.Segments.Count];
        RowLevels = [.. input.Options.PerpLevels];
        RowOrderByPerp = [.. Enumerable.Range(0, RowLevels.Length)
            .OrderBy(i => Math.Abs(RowLevels[i]))
            .ThenBy(i => i)];
    }

    internal TextLayoutLine Line { get; }
    internal TextOutlineSizing Sizing { get; }
    internal TextLayoutOptions Options { get; }
    internal double Height { get; }
    internal double Epsilon { get; }
    internal IReadOnlyList<double> Widths { get; }
    internal TextLayoutFrame Frame { get; }
    internal AlongIntervalIndex CollisionIndex { get; }
    internal List<PlanarSegment> Leaders { get; } = [];
    internal List<SegmentPlan> Segments { get; } = [];
    internal TextLayoutDecision?[] Decisions { get; }
    internal int[] RowLevels { get; }
    internal int[] RowOrderByPerp { get; }
    internal int MaxOccupiedLevel { get; set; }

    internal IReadOnlyList<TextLayoutDecision> Results() =>
        Array.ConvertAll(Decisions, static d => d!.Value);

    internal double WidthAt(int index)
    {
        double width = Widths.Count > index ? Widths[index] : 0;
        return width > 0 ? width : Sizing.Width;
    }

    internal XYZ World(int index, double alongCenter, double u, double v)
    {
        XYZ center = Line.Segments[index].Center;
        return center + (Frame.Along * (u - alongCenter)) + (Frame.Perpendicular * v);
    }

    internal int SideSign() =>
        Options.LeaderSide switch
        {
            LeaderSide.Outward => Line.Kind == TextLayoutChainKind.Perimeter ? 1 : -1,
            LeaderSide.Inward => Line.Kind == TextLayoutChainKind.Perimeter ? -1 : 1,
            _ => 1,
        };

    internal bool Chainable(double leftU, double leftWidth, double rightU, double rightWidth) =>
        (leftU + (leftWidth / 2)) + Epsilon <= rightU - (rightWidth / 2);
}
