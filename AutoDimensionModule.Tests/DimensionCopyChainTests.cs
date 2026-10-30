using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyChainTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;
    private static readonly double _padding = _tolerances.PositionFt;

    [Fact]
    public void EqualTwoWitnessChainIsReady() =>
        Assert.Equal(
            DimensionCopyStatus.Ready,
            DimensionCopyGeometry.ValidateChain([0, 2], [0, 2], _tolerances, out _));

    [Fact]
    public void EqualFourWitnessChainIsReady() =>
        Assert.Equal(
            DimensionCopyStatus.Ready,
            DimensionCopyGeometry.ValidateChain([0, 1, 2.5, 4], [0, 1, 2.5, 4], _tolerances, out _));

    [Fact]
    public void WitnessCountMismatchIsRejected()
    {
        DimensionCopyStatus status = DimensionCopyGeometry.ValidateChain([0, 1, 2], [0, 2], _tolerances, out string detail);

        Assert.Equal(DimensionCopyStatus.SegmentMismatch, status);
        Assert.Contains("witness count", detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ReversedWitnessOrderIsRejected() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateChain([0, 1, 2], [2, 1, 0], _tolerances, out _));

    [Fact]
    public void WitnessOffByThreeHundredFiftyMillimetresIsRejected() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateChain(
                [0, UnitManager.MmToFoot(1000)],
                [0, UnitManager.MmToFoot(1350)],
                _tolerances,
                out _));

    [Fact]
    public void WitnessOffByPointTwoMillimetresIsAccepted() =>
        Assert.Equal(
            DimensionCopyStatus.Ready,
            DimensionCopyGeometry.ValidateChain(
                [0, UnitManager.MmToFoot(1000)],
                [0, UnitManager.MmToFoot(1000.2)],
                _tolerances,
                out _));

    [Fact]
    public void DuplicateWitnessIsRejected() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateChain([0, 1, 1], [0, 1, 1], _tolerances, out _));

    [Fact]
    public void SegmentMismatchBeyondToleranceIsRejected()
    {
        DimensionCopyStatus status = DimensionCopyGeometry.ValidateChain(
            [0, UnitManager.MmToFoot(1000), UnitManager.MmToFoot(2000)],
            [UnitManager.MmToFoot(100), UnitManager.MmToFoot(700), UnitManager.MmToFoot(2000)],
            _tolerances,
            out string detail);

        Assert.Equal(DimensionCopyStatus.SegmentMismatch, status);
        Assert.Contains("segment", detail, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoReferenceDimensionWithoutSegmentsUsesWholeValue() =>
        Assert.Equal(
            DimensionCopyStatus.Ready,
            DimensionCopyGeometry.ValidateMeasurements(
                [2],
                reported: [],
                wholeValue: 2,
                _tolerances,
                out _));

    [Fact]
    public void WholeValueMismatchIsRejected() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateMeasurements(
                [2],
                reported: [],
                wholeValue: 3,
                _tolerances,
                out _));

    [Fact]
    public void ReportedSegmentsMustMatchEveryInterval() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateMeasurements(
                [1, 1],
                reported: [1, 2.5],
                wholeValue: null,
                _tolerances,
                out _));

    [Fact]
    public void SignatureIgnoresReversedLineDirection()
    {
        CopyLinePlan forward = CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(5, 0, 0), 1e-6)!.Value;
        CopyLinePlan backward = CopyLinePlan.TryCreate(new XYZ(5, 0, 0), new XYZ(0, 0, 0), 1e-6)!.Value;
        CopyWitness[] forwardWitnesses =
        [
            new(1, false, 1, 0),
            new(2, false, 3, 0),
        ];
        CopyWitness[] backwardWitnesses =
        [
            new(2, false, 2, 0),
            new(1, false, 4, 0),
        ];

        CopyChainSignature first = DimensionCopyGeometry.Signature(forward, forwardWitnesses);
        CopyChainSignature second = DimensionCopyGeometry.Signature(backward, backwardWitnesses);

        Assert.True(DimensionCopyGeometry.SameSignature(first, second, _tolerances));
        Assert.Equal([1L, 2L], first.HostIds);
    }

    [Fact]
    public void SignatureRejectsDifferentHosts()
    {
        CopyLinePlan line = CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(5, 0, 0), 1e-6)!.Value;
        CopyChainSignature first = DimensionCopyGeometry.Signature(line, [new(1, false, 1, 0), new(2, false, 3, 0)]);
        CopyChainSignature second = DimensionCopyGeometry.Signature(line, [new(1, false, 1, 0), new(3, false, 3, 0)]);

        Assert.False(DimensionCopyGeometry.SameSignature(first, second, _tolerances));
    }

    [Fact]
    public void SignatureIsTolerantWithinToleranceOnly()
    {
        CopyLinePlan line = CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(5, 0, 0), 1e-6)!.Value;
        CopyChainSignature first = DimensionCopyGeometry.Signature(line, [new(1, false, 1, 0), new(2, false, 3, 0)]);
        CopyChainSignature near = DimensionCopyGeometry.Signature(line, [new(1, false, 1.0001, 0), new(2, false, 3, 0)]);
        CopyChainSignature far = DimensionCopyGeometry.Signature(line, [new(1, false, 2.5, 0), new(2, false, 3, 0)]);

        Assert.True(DimensionCopyGeometry.SameSignature(first, near, _tolerances));
        Assert.False(DimensionCopyGeometry.SameSignature(first, far, _tolerances));
    }

    [Fact]
    public void GridCrossingReportsAlongCoordinate()
    {
        CopyLinePlan line = CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(10, 0, 0), 1e-6)!.Value;

        double? along = DimensionCopyGeometry.CrossingAlong(line, new XYZ(4, -5, 0), new XYZ(0, 1, 0), 20);

        Assert.Equal(4, along);
    }

    [Fact]
    public void GridOutsideItsExtentDoesNotCross() =>
        Assert.Null(DimensionCopyGeometry.CrossingAlong(
            CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(10, 0, 0), 1e-6)!.Value,
            new XYZ(4, 6, 0),
            new XYZ(0, 1, 0),
            5));

    [Fact]
    public void UnboundLineIsBoundedFromWitnessCoordinates()
    {
        CopyLinePlan line = DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0),
            new XYZ(1, 0, 0),
            [2, 5],
            _padding,
            1e-6)!.Value;

        Assert.Equal(2 - _padding, line.Start.X, 9);
        Assert.Equal(0, line.Start.Y, 9);
        Assert.Equal(5 + _padding, line.End.X, 9);
        Assert.Equal(1, line.Direction.X, 9);
        Assert.Equal(0, line.Direction.Y, 9);
        Assert.Equal(3 + (2 * _padding), line.Length, 9);
    }

    [Fact]
    public void ReversedUnboundLineKeepsItsDirection()
    {
        CopyLinePlan line = DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0),
            new XYZ(-2, 0, 0),
            [2, 5],
            _padding,
            1e-6)!.Value;

        Assert.Equal(-(2 - _padding), line.Start.X, 9);
        Assert.Equal(-(5 + _padding), line.End.X, 9);
        Assert.Equal(-1, line.Direction.X, 9);
        Assert.Equal(3 + (2 * _padding), line.Length, 9);
    }

    [Fact]
    public void VerticalUnboundLineIsBoundedAlongY()
    {
        CopyLinePlan line = DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(3, 7, 0),
            new XYZ(0, 1, 0),
            [0, 4],
            _padding,
            1e-6)!.Value;

        Assert.Equal(3, line.Start.X, 9);
        Assert.Equal(7 - _padding, line.Start.Y, 9);
        Assert.Equal(11 + _padding, line.End.Y, 9);
        Assert.Equal(0, line.Direction.X, 9);
        Assert.Equal(1, line.Direction.Y, 9);
    }

    [Fact]
    public void UnboundLineOriginIsNotAssumedToSitAtTheChain()
    {
        CopyLinePlan line = DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(1000, -2000, 0),
            new XYZ(1, 0, 0),
            [UnitManager.MmToFoot(5000), UnitManager.MmToFoot(5003)],
            _padding,
            1e-6)!.Value;

        Assert.Equal(1000 + UnitManager.MmToFoot(5000) - _padding, line.Start.X, 6);
        Assert.Equal(1000 + UnitManager.MmToFoot(5003) + _padding, line.End.X, 6);
    }

    [Fact]
    public void MultiWitnessUnboundLineSpansFirstToLastWitness()
    {
        CopyLinePlan line = DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0),
            new XYZ(1, 0, 0),
            [1, 1.5, 1.25, 9],
            _padding,
            1e-6)!.Value;

        Assert.Equal(1 - _padding, line.Start.X, 9);
        Assert.Equal(9 + _padding, line.End.X, 9);
    }

    [Fact]
    public void UnboundLineWithoutDistanceBetweenWitnessesIsRejected() =>
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0),
            new XYZ(1, 0, 0),
            [3, 3],
            _padding,
            1e-6));

    [Fact]
    public void UnboundLineWithFewerThanTwoWitnessesIsRejected() =>
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0),
            new XYZ(1, 0, 0),
            [3],
            _padding,
            1e-6));

    [Fact]
    public void UnboundLineWithoutXyDirectionIsRejected() =>
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0),
            new XYZ(0, 0, 1),
            [0, 5],
            _padding,
            1e-6));

    [Fact]
    public void UnboundLineWithNonNumericCoordinatesIsRejected()
    {
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0), new XYZ(1, 0, 0), [0, double.NaN], _padding, 1e-6));
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0), new XYZ(1, 0, 0), [double.NegativeInfinity, 5], _padding, 1e-6));
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0), new XYZ(1, 0, 0), [0, 5], double.PositiveInfinity, 1e-6));
        Assert.Null(DimensionCopyGeometry.BoundUnboundLine(
            new XYZ(0, 0, 0), new XYZ(double.NaN, 0, 0), [0, 5], _padding, 1e-6));
    }

    [Fact]
    public void ParallelGridDoesNotCross() =>
        Assert.Null(DimensionCopyGeometry.CrossingAlong(
            CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(10, 0, 0), 1e-6)!.Value,
            new XYZ(0, 6, 0),
            new XYZ(1, 0, 0),
            5));
}
