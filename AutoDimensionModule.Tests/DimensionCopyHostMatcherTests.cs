using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyHostMatcherTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;

    [Fact]
    public void IdenticalWallMatches()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis target = Wall(10, 0, 0, 5, 0, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([source], [target], _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, match.Status);
        Assert.Equal([0], match.TargetBySource);
    }

    [Fact]
    public void ReversedWallAxisMatches()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis target = Wall(10, 5, 0, 0, 0, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([source], [target], _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, match.Status);
    }

    [Fact]
    public void WallShiftedByThreeHundredFiftyMillimetresIsNotFound()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis target = Wall(10, 0, UnitManager.MmToFoot(350), 5, UnitManager.MmToFoot(350), widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([source], [target], _tolerances);

        Assert.Equal(DimensionCopyStatus.HostNotFound, match.Status);
        Assert.Equal(-1, match.TargetBySource[0]);
    }

    [Fact]
    public void WallWithDifferentThicknessIsNotFound()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis target = Wall(10, 0, 0, 5, 0, widthMm: 210);

        Assert.Equal(
            DimensionCopyStatus.HostNotFound,
            Match([source], [target], _tolerances).Status);
    }

    [Fact]
    public void TwoIdenticalCandidatesAreAmbiguous()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis first = Wall(10, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis second = Wall(11, 0, 0, 5, 0, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([source], [first, second], _tolerances);

        Assert.Equal(DimensionCopyStatus.AmbiguousHost, match.Status);
    }

    [Fact]
    public void TwoSourceHostsOnOneTargetAreAmbiguous()
    {
        CopyHostAxis first = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis second = Wall(2, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis target = Wall(10, 0, 0, 5, 0, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([first, second], [target], _tolerances);

        Assert.Equal(DimensionCopyStatus.AmbiguousHost, match.Status);
    }

    [Fact]
    public void WallAndGridNeverMatchEvenAtSamePlace()
    {
        CopyHostAxis source = Wall(1, 0, 0, 0, 5, widthMm: 200);
        CopyHostAxis grid = Grid(20, 0, 0, 0, 5);

        Assert.Equal(
            DimensionCopyStatus.HostNotFound,
            Match([source], [grid], _tolerances).Status);
    }

    [Fact]
    public void GridMatchesItselfWithDifferentExtentsAndDirection()
    {
        CopyHostAxis source = Grid(20, 0, -2, 0, 8);
        CopyHostAxis target = Grid(20, 0, 10, 0, -6);

        DimensionCopyGeometry.HostMatch match = Match([source], [target], _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, match.Status);
    }

    [Fact]
    public void RotatedCandidateIsNotFound()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis rotated = Wall(10, 0, 0, UnitManager.MmToFoot(5000), UnitManager.MmToFoot(10), widthMm: 200);

        Assert.Equal(
            DimensionCopyStatus.HostNotFound,
            Match([source], [rotated], _tolerances).Status);
    }

    [Fact]
    public void ShorterTargetWallThroughAnchorMatches()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis shorter = Wall(10, UnitManager.MmToFoot(100), 0, 4, 0, widthMm: 200);

        Assert.Equal(DimensionCopyStatus.Ready, Match([source], [shorter], _tolerances).Status);
    }

    [Fact]
    public void TargetWallMissingAnchorIsNotFound()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis aside = Wall(10, 3, 0, 5, 0, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([source], [aside], _tolerances);

        Assert.Equal(DimensionCopyStatus.HostNotFound, match.Status);
        Assert.Contains("source wall 1", match.Detail);
    }

    [Fact]
    public void SplitTargetWallPicksPieceThroughAnchor()
    {
        CopyHostAxis source = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis left = Wall(10, -3, 0, 2, 0, widthMm: 200);
        CopyHostAxis right = Wall(11, 3, 0, 9, 0, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match([source], [right, left], _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, match.Status);
        Assert.Equal([1], match.TargetBySource);
    }

    [Fact]
    public void MappingIsIndependentOfTargetOrder()
    {
        CopyHostAxis first = Wall(1, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis second = Wall(2, 0, 8, 5, 8, widthMm: 200);
        CopyHostAxis firstTarget = Wall(10, 0, 0, 5, 0, widthMm: 200);
        CopyHostAxis secondTarget = Wall(11, 0, 8, 5, 8, widthMm: 200);

        DimensionCopyGeometry.HostMatch match = Match(
            [first, second],
            [secondTarget, firstTarget],
            _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, match.Status);
        Assert.Equal([1, 0], match.TargetBySource);
    }

    [Fact]
    public void FaceCenterMatchesWallWhenDimensionLineIsBeyondItsEnd()
    {
        // Линия размера на y = 8, стена идёт от y = 0 до y = 5: линия за её концом.
        CopyLinePlan line = CopyLinePlan.TryCreate(new XYZ(0, 8, 0), new XYZ(10, 8, 0), 1e-6)!.Value;
        var witness = new CopyWitness(1, IsGrid: false, Along: 0, Offset: -6);
        CopyHostAxis source = Wall(1, 0, 0, 0, 5, widthMm: 200);
        CopyHostAxis target = Wall(10, 0, 0, 0, 4, widthMm: 200);

        XYZ onLine = line.PointAt(witness.Along);
        XYZ center = DimensionCopyGeometry.FaceCenter(line, witness);

        Assert.Equal(
            DimensionCopyStatus.HostNotFound,
            DimensionCopyGeometry.MatchHosts([source], [onLine], [target], _tolerances).Status);
        Assert.Equal(
            DimensionCopyStatus.Ready,
            DimensionCopyGeometry.MatchHosts([source], [center], [target], _tolerances).Status);
    }

    /// <summary>Точка привязки — x = 1 ft на оси источника (там её пересекает линия размера).</summary>
    private static DimensionCopyGeometry.HostMatch Match(
        IReadOnlyList<CopyHostAxis> sources,
        IReadOnlyList<CopyHostAxis> targets,
        DimensionCopyTolerances tolerances)
        => DimensionCopyGeometry.MatchHosts(
            sources,
            [.. sources.Select(static source => source.Start + (source.Direction * Math.Min(1, source.Length)))],
            targets,
            tolerances);

    internal static CopyHostAxis Wall(long id, double x0, double y0, double x1, double y1, double widthMm) =>
        CopyHostAxis.TryCreate(
            id,
            isGrid: false,
            new XYZ(x0, y0, 0),
            new XYZ(x1, y1, 0),
            UnitManager.MmToFoot(widthMm),
            minimumLength: 1e-6)!.Value;

    internal static CopyHostAxis Grid(long id, double x0, double y0, double x1, double y1) =>
        CopyHostAxis.TryCreate(
            id,
            isGrid: true,
            new XYZ(x0, y0, 0),
            new XYZ(x1, y1, 0),
            thickness: 0,
            minimumLength: 1e-6)!.Value;
}
