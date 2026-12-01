using CommonUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class BatchSplitterTests
{
    [Fact]
    public void ApplyRejectsOnlyBadItemsAndAppliesTheRest()
    {
        int[] bad = [3, 7];
        List<int> applied = [];
        List<int> rejected = [];

        int count = BatchSplitter.Apply(Enumerable.Range(1, 10).ToList(), batch =>
        {
            if (batch.Any(item => Array.IndexOf(bad, item) >= 0))
            {
                return null;
            }

            applied.AddRange(batch);
            return batch.Count;
        }, rejected.Add);

        Assert.Equal(8, count);
        Assert.Equal([1, 2, 4, 5, 6, 8, 9, 10], applied);
        Assert.Equal(bad, rejected);
    }
}
