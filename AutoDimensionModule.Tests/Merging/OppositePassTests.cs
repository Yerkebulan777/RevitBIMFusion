using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class OppositePassTests
{
    [Theory]
    [InlineData(1, -1, -1, 1, 2)]
    [InlineData(1, 1, -1, 1)]
    public void ScoreTiesAreAnchoredAtBestGroupScoreInEveryPermutation(int firstNormal, int secondNormal, int thirdNormal, params int[] expected)
    {
        double[] originalScores = [5.000, 5.004, 5.008];
        int[] originalNormals = [firstNormal, secondNormal, thirdNormal];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] permutation in permutations)
        {
            double[] scores = [.. permutation.Select(i => originalScores[i])];
            int[] normals = [.. permutation.Select(i => originalNormals[i])];
            var drop = new bool[3];
            OppositePass.ResolveOpposingPairs(3,
                i => [.. Enumerable.Range(0, 3).Where(other => other != i)],
                (_, _) => true,
                (first, second) => Math.Abs(scores[first] - scores[second]) < DimensionThresholds.DimLineScoreTieShare
                    ? normals[second].CompareTo(normals[first])
                    : scores[second].CompareTo(scores[first]),
                (_, _) => { }, drop, i => scores[i]);
            Assert.Equal(expected, permutation.Where((_, i) => !drop[i]).OrderBy(i => i));
        }
    }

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

        OppositePass.ResolveOpposingPairs(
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
    public void TieIsRejudgedAfterTheSurvivorTakesAnotherLine()
    {
        int[] score = [0, 0, -1];
        int[][] neighbors = [[1, 2], [0], [0]];
        var drop = new bool[3];

        OppositePass.ResolveOpposingPairs(
            3,
            index => neighbors[index],
            (_, _) => true,
            (line, sibling) => score[sibling].CompareTo(score[line]),
            (winner, _) => score[winner] = 2,
            drop);

        Assert.False(drop[0]);
        Assert.True(drop[1]);
        Assert.True(drop[2]);
    }

    [Fact]
    public void PairOutsideTheOldThresholdIsRejudgedAfterTheWeightChanges()
    {
        bool wide = false;
        int[][] neighbors = [[1, 2], [0], [0]];
        var drop = new bool[3];

        OppositePass.ResolveOpposingPairs(
            3,
            index => neighbors[index],
            (line, sibling) => wide || line == 2 || sibling == 2,
            (line, _) => line == 2 ? 1 : -1,
            (winner, _) => wide = winner == 0,
            drop);

        Assert.False(drop[0]);
        Assert.True(drop[1]);
        Assert.True(drop[2]);
    }

    [Fact]
    public void TieKeepsBoth()
    {
        var drop = new bool[2];
        OppositePass.ResolveOpposingPairs(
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
