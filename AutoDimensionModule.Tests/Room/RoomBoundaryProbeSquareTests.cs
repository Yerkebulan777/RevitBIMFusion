using AutoDimensionModule.Perimeter;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

// The search square (RoomSquareMm / PerimeterSquareMm) around a probe point must see
// wall lines whose section crosses the square: parallel and perpendicular walls are
// seen at their axis distance, diagonal walls are not, and walls outside the square
// are not seen even when close. Geometry mirrors the production probe: the probe box
// is the square around the midpoint, the wall section is the plan bounding box.
public class RoomBoundaryProbeSquareTests
{
    private const double CutZ = 0;

    [Fact]
    public void DefaultSearchSquareIs300Mm()
    {
        Assert.Equal(300, DimensionThresholds.RoomSquareMm);
        Assert.Equal(300, DimensionThresholds.PerimeterSquareMm);
    }

    [Fact]
    public void ParallelWallCrossingSquareIsSeenAtAxisDistance()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // Wall along X, axis 50 mm above the probe center, section 200 mm wide.
        Outline section = WallSection(new XYZ(Mm(-1000), Mm(50), CutZ), new XYZ(Mm(1000), Mm(50), CutZ), 200);

        double distance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [Axis(new XYZ(Mm(-1000), Mm(50), CutZ), new XYZ(Mm(1000), Mm(50), CutZ))]);

        Assert.Equal(Mm(50), distance, 6);
    }

    [Fact]
    public void PerpendicularWallCrossingSquareIsSeen()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // Wall along Y through the probe center: perpendicular to the probed segment.
        Outline section = WallSection(new XYZ(Mm(0), Mm(-1000), CutZ), new XYZ(Mm(0), Mm(1000), CutZ), 200);

        double distance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [Axis(new XYZ(Mm(0), Mm(-1000), CutZ), new XYZ(Mm(0), Mm(1000), CutZ))]);

        Assert.Equal(0, distance, 6);
    }

    [Fact]
    public void DiagonalWallCrossingSquareIsNotSeen()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // 45° wall straight through the square center: the probe accepts only
        // parallel and perpendicular walls, so the wall stays invisible.
        Outline section = WallSection(new XYZ(Mm(-1000), Mm(-1000), CutZ), new XYZ(Mm(1000), Mm(1000), CutZ), 200);

        double distance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [Axis(new XYZ(Mm(-1000), Mm(-1000), CutZ), new XYZ(Mm(1000), Mm(1000), CutZ))]);

        Assert.True(double.IsPositiveInfinity(distance));
    }

    [Fact]
    public void WallBeyondSquareIsNotSeen()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // Parallel wall 1000 mm away: its section does not reach the square.
        Outline section = WallSection(new XYZ(Mm(-1000), Mm(1000), CutZ), new XYZ(Mm(1000), Mm(1000), CutZ), 200);

        double distance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [Axis(new XYZ(Mm(-1000), Mm(1000), CutZ), new XYZ(Mm(1000), Mm(1000), CutZ))]);

        Assert.True(double.IsPositiveInfinity(distance));
    }

    [Fact]
    public void WideSquareSeesWallTheNarrowSquareMisses()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // Wall along X with axis 200 mm from the probe center; the 200 mm wide
        // section starts 100 mm from the center, so only the 300 mm square reaches it.
        Outline section = WallSection(new XYZ(Mm(-1000), Mm(200), CutZ), new XYZ(Mm(1000), Mm(200), CutZ), 200);
        RoomBoundaryWallProbe.WallAxis axis = Axis(new XYZ(Mm(-1000), Mm(200), CutZ), new XYZ(Mm(1000), Mm(200), CutZ));

        Assert.True(double.IsPositiveInfinity(RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 150), section, [axis])));
        Assert.Equal(Mm(200), RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [axis]), 6);

        // The configured square (RoomSquareMm) sees the same wall too.
        Assert.Equal(Mm(200), RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, DimensionThresholds.RoomSquareMm), section, [axis]), 6);
    }

    [Fact]
    public void WallEndInsideSquareIsSeenAtEndDistance()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // Wall along X starts 100 mm right of the center: inside the square the
        // distance clamps to the wall end.
        Outline section = WallSection(new XYZ(Mm(100), Mm(0), CutZ), new XYZ(Mm(1000), Mm(0), CutZ), 20);

        double distance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [Axis(new XYZ(Mm(100), Mm(0), CutZ), new XYZ(Mm(1000), Mm(0), CutZ))]);

        Assert.Equal(Mm(100), distance, 6);
    }

    [Fact]
    public void WallOutsideSquareIsNotSeenEvenIfClose()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        // Wall along X starts 200 mm right of the center: only 50 mm beyond the
        // square edge, but nothing of the wall crosses the square.
        Outline section = WallSection(new XYZ(Mm(200), Mm(0), CutZ), new XYZ(Mm(1000), Mm(0), CutZ), 20);

        double distance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, ProbeBox(XYZ.Zero, 300), section, [Axis(new XYZ(Mm(200), Mm(0), CutZ), new XYZ(Mm(1000), Mm(0), CutZ))]);

        Assert.True(double.IsPositiveInfinity(distance));
    }

    [Fact]
    public void NearestOfTwoCrossingWallsHasSmallestDistance()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(XYZ.Zero, XYZ.BasisX);
        Outline near = WallSection(new XYZ(Mm(-1000), Mm(50), CutZ), new XYZ(Mm(1000), Mm(50), CutZ), 200);
        Outline far = WallSection(new XYZ(Mm(-1000), Mm(120), CutZ), new XYZ(Mm(1000), Mm(120), CutZ), 20);
        Outline box = ProbeBox(XYZ.Zero, 300);

        double nearDistance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, box, near, [Axis(new XYZ(Mm(-1000), Mm(50), CutZ), new XYZ(Mm(1000), Mm(50), CutZ))]);
        double farDistance = RoomBoundaryWallProbe.SeenWallDistanceFt(probe, box, far, [Axis(new XYZ(Mm(-1000), Mm(120), CutZ), new XYZ(Mm(1000), Mm(120), CutZ))]);

        Assert.Equal(Mm(50), nearDistance, 6);
        Assert.Equal(Mm(120), farDistance, 6);
        Assert.True(nearDistance < farDistance);
    }

    private static RoomBoundaryWallProbe.ProbeSquare Probe(XYZ center, XYZ direction) => new(center, direction);

    private static RoomBoundaryWallProbe.WallAxis Axis(XYZ start, XYZ end) => new(start, end);

    // The probe box production builds around a point: the search square on CutZ.
    private static Outline ProbeBox(XYZ center, double squareMm) =>
        PlanOutline.CreateFromBounds(
            center.X - Mm(squareMm / 2),
            center.Y - Mm(squareMm / 2),
            center.X + Mm(squareMm / 2),
            center.Y + Mm(squareMm / 2),
            CutZ);

    // The wall section production captures: the plan bounding box of the wall,
    // the axis expanded by half the wall width on both plan axes.
    private static Outline WallSection(XYZ axisStart, XYZ axisEnd, double widthMm)
    {
        double half = Mm(widthMm / 2);
        return PlanOutline.CreateFromBounds(
            Math.Min(axisStart.X, axisEnd.X) - half,
            Math.Min(axisStart.Y, axisEnd.Y) - half,
            Math.Max(axisStart.X, axisEnd.X) + half,
            Math.Max(axisStart.Y, axisEnd.Y) + half,
            CutZ);
    }
}
