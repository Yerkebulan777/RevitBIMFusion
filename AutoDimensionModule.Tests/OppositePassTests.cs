using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class OppositePassTests
{
    [Fact]
    public void EarlierWinnerIsRevisitedAfterItAdoptsIds()
    {
        HashSet<int>[] ids =
        [
            [1],
            [2],
            [3],
            [1, 2, 3],
        ];
        int[] score = [30, 10, 20, 5];
        var drop = new bool[4];

        OppositePass.Run(
            4,
            Shared,
            IsPair,
            (line, sibling) => score[sibling].CompareTo(score[line]),
            (winner, loser) => ids[winner].UnionWith(ids[loser]),
            drop);

        Assert.False(drop[0]);
        Assert.True(drop[1]);
        Assert.True(drop[2]);
        Assert.True(drop[3]);

        IReadOnlyList<int> Shared(int line)
        {
            var siblings = new List<int>();
            for (int other = 0; other < ids.Length; other++)
            {
                if (other != line && ids[line].Overlaps(ids[other]))
                {
                    siblings.Add(other);
                }
            }

            return siblings;
        }

        static bool IsPair(int line, int sibling)
        {
            (int left, int right) = line < sibling ? (line, sibling) : (sibling, line);
            return (left, right) is not ((0, 3) or (1, 2) or (1, 3));
        }
    }

    [Fact]
    public void TieKeepsBoth()
    {
        var drop = new bool[2];
        OppositePass.Run(
            2,
            static line => [line == 0 ? 1 : 0],
            static (_, _) => true,
            static (_, _) => 0,
            static (_, _) => { },
            drop);

        Assert.False(drop[0]);
        Assert.False(drop[1]);
    }
}
