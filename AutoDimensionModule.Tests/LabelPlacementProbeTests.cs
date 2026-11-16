using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelPlacementProbeTests
{
    [Theory]
    [InlineData(3, 1)]
    [InlineData(3, 0.5)]
    [InlineData(3, 2)]
    [InlineData(6, 1)]
    public void EveryMovedCandidateStartsAtWidthThenHalfHeightPitch(double width, double height)
    {
        var label = Label() with { Width = width, Height = height, Length = 4 * (width + height) };
        Assert.Equal(0.5 * height, label.AlongPitch, 9);
        foreach (LabelKind kind in new[] { LabelKind.FitLong, LabelKind.RowShort, LabelKind.ChainEndShort })
        {
            IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, new LabelRole(kind, AlongDirection.Both));
            Assert.All(
                candidates.Where(candidate => candidate.Step > 0),
                candidate => Assert.Equal(
                    width + ((candidate.Step - 1) * height * 0.5),
                    Math.Abs(candidate.AlongShift),
                    9));
            Assert.Contains(candidates, candidate => candidate.AlongShift == -width);
            Assert.Contains(candidates, candidate => candidate.AlongShift == width);
        }
    }

    [Fact]
    public void WideLabelRanksOnLineStepBeforeFirstRow()
    {
        // Шкала ранжирования 1.25·H, не W: иначе широкая подпись раньше уходит в ряд.
        var label = Label() with { Width = 6, Height = 1, Length = 100 };
        LabelCandidate[] candidates = [.. LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.FitLong, AlongDirection.None))];
        int firstStep = Array.FindIndex(candidates, candidate => candidate.Row == 0 && candidate.Step == 1);
        int firstRow = Array.FindIndex(candidates, candidate => candidate.Row == 1);
        Assert.InRange(firstStep, 0, firstRow - 1);
    }

    [Theory]
    [InlineData(3, 3, 1, 0)]
    [InlineData(10, 3, 1, 1)]
    [InlineData(10, 3, 0.5, 2)]
    [InlineData(3, 3, 2, 0)]
    [InlineData(40, 3, 1, 9)]
    [InlineData(6, 3, 1, 0)]
    [InlineData(5.999, 3, 1, 0)]
    [InlineData(10, 6, 1, 0)]
    public void FitSearchLimitUsesWidthBasedFirstShift(double length, double width, double height, int expectedMaxStep)
    {
        var label = Label() with { Length = length, Width = width, Height = height };
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.FitMedium, AlongDirection.None));
        LabelCandidate[] onLine = [.. candidates.Where(candidate => candidate.Row == 0)];
        double Offset(int step) => step == 0 ? 0 : width + (height * (step - 1) * 0.5);
        bool IsStep(LabelCandidate candidate) => Math.Abs(Math.Abs(candidate.AlongShift) - Offset(candidate.Step)) <= 1e-9;
        double room = ((length - width) / 2) - LabelLayoutConfig.CalculateFitSegmentEndGap(1);
        // Too short for the first step, but with room: one slide-to-end slot per side.
        int ends = expectedMaxStep == 0 && room > 1e-9 ? 2 : 0;
        Assert.Equal(expectedMaxStep, onLine.Where(IsStep).Max(candidate => candidate.Step));
        Assert.Equal(1 + (2 * expectedMaxStep) + ends, onLine.Length);
        Assert.All(onLine.Where(candidate => !IsStep(candidate)), candidate =>
        {
            Assert.Equal(room, Math.Abs(candidate.AlongShift), 9);
            Assert.Equal(1, candidate.Step);
        });
        Assert.All(onLine.Where(candidate => candidate.Step > 0), candidate =>
            Assert.True(Math.Abs(candidate.AlongShift) + (width / 2) + LabelLayoutConfig.CalculateFitSegmentEndGap(candidate.Step) <= (length / 2) + 1e-9));
        Assert.Equal(label.DefaultPosition, Assert.Single(onLine, candidate => candidate.Step == 0).Position);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(90, -2)]
    [InlineData(37, 5)]
    [InlineData(37, -5)]
    public void ShiftedFitFramesKeepEndGapFromBothSegmentEnds(double angleDegrees, double initialAlong)
    {
        double radians = angleDegrees * Math.PI / 180;
        var along = new LabelPoint(Math.Cos(radians), Math.Sin(radians));
        var origin = new LabelPoint(10, 20);
        var label = Label() with
        {
            Length = 10,
            Origin = origin,
            Along = along,
            Normal = along.Perp,
            DefaultPosition = origin + (along * initialAlong) + along.Perp,
        };
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.FitLong, AlongDirection.None));
        LabelCandidate[] moved = [.. candidates.Where(candidate => candidate.Step > 0 && candidate.Row == 0)];
        Assert.NotEmpty(moved);
        Assert.All(moved, candidate =>
        {
            double centerAlong = (candidate.Frame.Center - origin).Dot(along);
            double nearEndGap = (label.Length / 2) - Math.Abs(centerAlong) - candidate.Frame.HalfWidth;
            Assert.True(nearEndGap >= LabelLayoutConfig.CalculateFitSegmentEndGap(candidate.Step) - 1e-9);
            Assert.Equal(0, candidate.Row);
        });
        Assert.Equal(label.DefaultPosition, Assert.Single(candidates, candidate => candidate.Step == 0).Position);
    }

    [Fact]
    public void TerminalRaisedCandidatesTryNearRowsBeforeFarRows()
    {
        var candidates = LabelCandidates.BuildCandidates(Label(), new LabelRole(LabelKind.ChainEndShort, AlongDirection.Positive));
        var near = candidates.First(candidate => candidate.Row == 1 && candidate.Side > 0 && candidate.Step == 1);
        var far = candidates.First(candidate => candidate.Row == 2 && candidate.Side > 0 && candidate.Step == 1);
        Assert.True(LabelCandidates.ComparePreference(near, far) < 0);
    }

    private static LayoutLabel Label() => new(0, 0, 0, 0.7, new LabelPoint(10, 20), new LabelPoint(10, 20), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}
