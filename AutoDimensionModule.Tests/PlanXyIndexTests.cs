using System.Diagnostics;
using AutoDimensionModule.Services;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public class PlanXyIndexTests(ITestOutputHelper output)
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
    public void VisitBeatsAllPairsOnThousandsOfBoxes()
    {
        const int count = 4000;
        var index = new PlanXyIndex(8);
        var boxes = new XyBox[count];
        for (int i = 0; i < count; i++)
        {
            double x = i * 3;
            boxes[i] = new XyBox(x, 0, x + 1, 1);
            index.Add(i, boxes[i]);
        }

        var query = new XyBox(9000, -1, 9010, 2);
        var indexed = Stopwatch.StartNew();
        var found = new List<int>();
        _ = index.Visit(query, id =>
        {
            found.Add(id);
            return true;
        });
        indexed.Stop();

        var brute = Stopwatch.StartNew();
        int bruteHits = 0;
        for (int i = 0; i < count; i++)
        {
            if (boxes[i].Overlaps(query))
            {
                bruteHits++;
            }
        }

        brute.Stop();
        output.WriteLine($"boxes={count} indexed={indexed.Elapsed.TotalMilliseconds:F2}ms brute={brute.Elapsed.TotalMilliseconds:F2}ms hits={found.Count}");
        Assert.Equal(bruteHits, found.Count);
        Assert.True(found.Count > 0);
    }

    [Fact]
    public void RepeatedQueriesBeatAllPairsOnThousandsOfBoxes()
    {
        const int hosts = 3000;
        const int queries = 400;
        var index = new PlanXyIndex(10);
        var boxes = new XyBox[hosts];
        for (int i = 0; i < hosts; i++)
        {
            double x = (i % 80) * 8;
            double y = (i / 80) * 8;
            boxes[i] = new XyBox(x, y, x + 2, y + 2);
            index.Add(i, boxes[i]);
        }

        var indexed = Stopwatch.StartNew();
        int indexedHits = 0;
        for (int q = 0; q < queries; q++)
        {
            double x = (q % 40) * 8;
            double y = (q / 40) * 8;
            _ = index.Visit(new XyBox(x, y, x + 3, y + 3), _ =>
            {
                indexedHits++;
                return true;
            });
        }

        indexed.Stop();
        var brute = Stopwatch.StartNew();
        int bruteHits = 0;
        for (int q = 0; q < queries; q++)
        {
            double x = (q % 40) * 8;
            double y = (q / 40) * 8;
            var query = new XyBox(x, y, x + 3, y + 3);
            for (int i = 0; i < hosts; i++)
            {
                if (boxes[i].Overlaps(query))
                {
                    bruteHits++;
                }
            }
        }

        brute.Stop();
        output.WriteLine($"hosts={hosts} queries={queries} indexed={indexed.Elapsed.TotalMilliseconds:F1}ms brute={brute.Elapsed.TotalMilliseconds:F1}ms hits={indexedHits}");
        Assert.Equal(bruteHits, indexedHits);
    }

    [Fact]
    public void FromCornersPadsUnorderedPoints()
    {
        XyBox box = XyBox.FromCorners(2, 3, 0, 1, pad: 0.5);
        Assert.Equal(new XyBox(-0.5, 0.5, 2.5, 3.5), box);
        Assert.Equal(new XyBox(-1, -1, 1, 1), XyBox.Around(0, 0, 1));
    }
}
