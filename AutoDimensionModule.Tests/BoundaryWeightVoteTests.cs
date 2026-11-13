using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

// Выбор веса линии голосованием элементов списка: большинства голосов, ничья — приоритет
// (Docs/AutoDimension-Model.md, «Вес грани»).
public sealed class BoundaryWeightVoteTests
{
    [Fact]
    public void MajorityOfElementsWinsOverPriority()
    {
        AssertVote(
            new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.RoomHole, "проём"),
                [2] = new(BoundaryWeight.Brickwork, "кладка 2"),
                [3] = new(BoundaryWeight.Brickwork, "кладка 3"),
            },
            BoundaryWeight.Brickwork,
            2);
    }

    [Fact]
    public void TieTakesHigherPriorityWeight()
    {
        AssertVote(
            new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.Brickwork, "кладка"),
                [2] = new(BoundaryWeight.Auxiliary, "бетон"),
            },
            BoundaryWeight.Brickwork,
            1);
    }

    [Fact]
    public void TieRoomHoleBeatsVisibleWeight()
    {
        AssertVote(
            new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.RoomHole, "проём"),
                [2] = new(BoundaryWeight.Brickwork, "кладка"),
            },
            BoundaryWeight.RoomHole,
            1);
    }

    [Fact]
    public void PreferredHostWinsAmongWinningWeight()
    {
        AssertVote(
            new Dictionary<long, BoundaryWeightVote>
            {
                [3] = new(BoundaryWeight.Brickwork, "кладка 3"),
                [5] = new(BoundaryWeight.Brickwork, "кладка 5"),
            },
            BoundaryWeight.Brickwork,
            5,
            preferredHostId: 5);
    }

    [Fact]
    public void InvalidIdsNeverBecomeHost()
    {
        AssertVote(
            new Dictionary<long, BoundaryWeightVote>
            {
                [0] = new(BoundaryWeight.Invisible, "hidden in view"),
                [7] = new(BoundaryWeight.Invisible, "hidden in view"),
            },
            BoundaryWeight.Invisible,
            7);
    }

    [Fact]
    public void UnknownWeightNormalizesToInvisible()
    {
        AssertVote(
            new Dictionary<long, BoundaryWeightVote> { [4] = new((BoundaryWeight)0, "?") },
            BoundaryWeight.Invisible,
            4);
    }

    [Fact]
    public void EmptyListElectsNothing()
        => Assert.Null(BoundaryWeightExtensions.ElectLineWeight(new Dictionary<long, BoundaryWeightVote>(), 0));

    private static void AssertVote(
        IReadOnlyDictionary<long, BoundaryWeightVote> votes,
        BoundaryWeight expectedWeight,
        long expectedHost,
        long preferredHostId = 0)
    {
        (BoundaryWeight weight, long hostId, string why) = BoundaryWeightExtensions.ElectLineWeight(votes, preferredHostId)!.Value;

        Assert.Equal(expectedWeight, weight);
        Assert.Equal(expectedHost, hostId);
        Assert.Equal(votes[expectedHost].Why, why);
    }
}
