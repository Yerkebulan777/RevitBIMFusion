using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanXyIndexTests
{
    [Fact]
    public void VisitFindsEveryOverlappingBoxAndMayAddNonOverlappingInSameCell()
    {
        var index = new PlanXyIndex(10);
        var boxes = new XyBox[80];
        var random = new Random(19);
        for (int i = 0; i < boxes.Length; i++)
        {
            double x = random.Next(-40, 40);
            double y = random.Next(-40, 40);
            boxes[i] = new XyBox(x, y, x + 3, y + 4);
            index.Add(i, boxes[i]);
        }

        var query = new XyBox(5, -2, 12, 6);
        var found = new HashSet<int>();
        _ = index.Visit(query, id =>
        {
            Assert.True(found.Add(id));
            return true;
        });

        for (int i = 0; i < boxes.Length; i++)
        {
            if (boxes[i].Overlaps(query))
            {
                Assert.Contains(i, found);
            }
        }
    }

    [Fact]
    public void OversizedBoxIsStillVisited()
    {
        var index = new PlanXyIndex(1);
        index.Add(0, new XyBox(-10000, 0, 10000, 1));
        index.Add(1, new XyBox(0, 0, 0.5, 0.5));
        var found = new HashSet<int>();
        _ = index.Visit(new XyBox(-1, -1, 1, 1), id =>
        {
            _ = found.Add(id);
            return true;
        });

        Assert.Contains(0, found);
        Assert.Contains(1, found);
    }

    [Fact]
    public void DisjointBoxesAreNotReportedAsOverlapping()
    {
        var index = new PlanXyIndex(10);
        index.Add(0, new XyBox(0, 0, 1, 1));
        index.Add(1, new XyBox(50, 50, 51, 51));
        var found = new List<int>();
        _ = index.Visit(new XyBox(0, 0, 1, 1), id =>
        {
            found.Add(id);
            return true;
        });

        Assert.Equal([0], found);
    }

    [Fact]
    public void VisitStopsWhenVisitorReturnsFalse()
    {
        var index = new PlanXyIndex(10);
        index.Add(0, new XyBox(0, 0, 1, 1));
        index.Add(1, new XyBox(0, 0, 1, 1));
        int seen = 0;
        bool completed = index.Visit(new XyBox(0, 0, 1, 1), _ =>
        {
            seen++;
            return false;
        });

        Assert.False(completed);
        Assert.Equal(1, seen);
    }

    [Fact]
    public void FromCornersPadsUnorderedPoints()
    {
        XyBox box = XyBox.FromCorners(2, 3, 0, 1, pad: 0.5);
        Assert.Equal(new XyBox(-0.5, 0.5, 2.5, 3.5), box);
        Assert.Equal(new XyBox(-1, -1, 1, 1), XyBox.Around(0, 0, 1));
    }
}
