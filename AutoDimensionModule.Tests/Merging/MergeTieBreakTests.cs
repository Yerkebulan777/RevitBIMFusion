using AutoDimensionModule.Merging;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class MergeTieBreakTests
{
    private static int[] Best(params (int Id, double Line, double Pair)[] items)
        => [.. RoomLineMerger.BestByTotal(items, static item => item.Line + item.Pair).Select(static item => item.Id)];

    [Fact]
    public void LargerTotalWins()
        => Assert.Equal([2], Best((1, 5, 3), (2, 4, 5)));

    [Fact]
    public void HigherPairCanOutweighLowerLine()
        => Assert.Equal([2], Best((1, 6, 1), (2, 5, 3)));

    [Fact]
    public void TotalsWithinTieShareAreEqual()
        => Assert.Equal([1, 2], Best((1, 0.5, 0.3), (2, 0.5, 0.296)));

    [Fact]
    public void IdenticalTotalsAreAllKept()
        => Assert.Equal([1, 2], Best((1, 5, 3), (2, 4, 4)));

    [Fact]
    public void EmptyInputHasNoWinner()
        => Assert.Empty(Best());
}
