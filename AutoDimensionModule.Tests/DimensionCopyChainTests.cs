using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyChainTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;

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
    public void WitnessOffByOneMillimetreIsRejected() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateChain(
                [0, UnitManager.MmToFoot(1000)],
                [0, UnitManager.MmToFoot(1001)],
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
    public void SegmentMismatchInsidePositionToleranceIsRejected()
    {
        DimensionCopyStatus status = DimensionCopyGeometry.ValidateChain(
            [0, UnitManager.MmToFoot(1000), UnitManager.MmToFoot(2000)],
            [UnitManager.MmToFoot(0.45), UnitManager.MmToFoot(999.6), UnitManager.MmToFoot(2000)],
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
                wholeValue: 2.1,
                _tolerances,
                out _));

    [Fact]
    public void ReportedSegmentsMustMatchEveryInterval() =>
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateMeasurements(
                [1, 1],
                reported: [1, 1.5],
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
        CopyChainSignature far = DimensionCopyGeometry.Signature(line, [new(1, false, 1.1, 0), new(2, false, 3, 0)]);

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
    public void ParallelGridDoesNotCross() =>
        Assert.Null(DimensionCopyGeometry.CrossingAlong(
            CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(10, 0, 0), 1e-6)!.Value,
            new XYZ(0, 6, 0),
            new XYZ(1, 0, 0),
            5));
}
