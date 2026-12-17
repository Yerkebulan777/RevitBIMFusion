using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyCreatedChainTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;
    private static readonly CopyLinePlan _line = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 10);
    private static readonly CopyWitness[] _witnesses = [new(1, false, 1, 0), new(2, false, 3, 0), new(3, true, 6, 0)];
    private static readonly DimensionCopyGeometry.ChainGeometry _planned = new(_line, _witnesses);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CreatedChainAcceptsReorderedReferencesAndEitherSegmentOrder(bool reverseLine, bool reverseSegments)
    {
        CopyLinePlan line = reverseLine ? new CopyLinePlan(new XYZ(10, 0, 0), new XYZ(-1, 0, 0), 10) : _line;
        var actual = new DimensionCopyGeometry.ChainGeometry(line, [_witnesses[2], _witnesses[0], _witnesses[1]]);
        double[] reported = reverseSegments ? [3, 2] : [2, 3];

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, () => (reported, null), _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, result.Status);
        Assert.Empty(result.Detail);
    }

    [Fact]
    public void CreatedChainRejectsOffLineBeforeReadingMeasurements()
    {
        var shifted = _line with { Start = new XYZ(0, 2, 0) };
        var actual = new DimensionCopyGeometry.ChainGeometry(shifted, _witnesses);

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, UnexpectedMeasurementRead, _tolerances);

        Assert.Equal(DimensionCopyStatus.Rejected, result.Status);
        Assert.Contains("created line off", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CreatedChainRejectsDifferentHostDespiteEqualLengths()
    {
        CopyWitness[] witnesses = [_witnesses[0], _witnesses[1] with { HostId = 99 }, _witnesses[2]];
        var actual = new DimensionCopyGeometry.ChainGeometry(_line, witnesses);

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, UnexpectedMeasurementRead, _tolerances);

        Assert.Equal(DimensionCopyStatus.Rejected, result.Status);
        Assert.Contains("created hosts", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CreatedChainRejectsMissingWitnessBeforeReadingMeasurements()
    {
        var actual = new DimensionCopyGeometry.ChainGeometry(_line, [_witnesses[0], _witnesses[2]]);

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, UnexpectedMeasurementRead, _tolerances);

        Assert.Equal(DimensionCopyStatus.Rejected, result.Status);
    }

    [Fact]
    public void CreatedChainKeepsWitnessMismatchAsRejected()
    {
        CopyWitness[] witnesses = [_witnesses[0], _witnesses[1] with { Along = 4.1 }, _witnesses[2]];
        var actual = new DimensionCopyGeometry.ChainGeometry(_line, witnesses);

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, UnexpectedMeasurementRead, _tolerances);

        Assert.Equal(DimensionCopyStatus.Rejected, result.Status);
        Assert.Contains("created witness mismatch", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CreatedChainChecksIntervalsEvenWhenEveryWitnessIsWithinTolerance()
    {
        CopyWitness[] witnesses = [_witnesses[0] with { Along = 1.6 }, _witnesses[1] with { Along = 2.4 }, _witnesses[2]];
        var actual = new DimensionCopyGeometry.ChainGeometry(_line, witnesses);

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, UnexpectedMeasurementRead, _tolerances);

        Assert.Equal(DimensionCopyStatus.Rejected, result.Status);
        Assert.Contains("created witness mismatch", result.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreatedChainReturnsSegmentMismatchWhenNeitherMeasurementOrderMatches(bool missingValues)
    {
        double[] reported = missingValues ? [] : [5, 5];

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, _planned, () => (reported, null), _tolerances);

        Assert.Equal(DimensionCopyStatus.SegmentMismatch, result.Status);
        Assert.Contains("created segments mismatch", result.Detail, StringComparison.Ordinal);
        Assert.Contains("between references mm", result.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public void CreatedChainWithTwoReferencesUsesWholeValue(double whole, bool accepted)
    {
        var chain = new DimensionCopyGeometry.ChainGeometry(_line, [_witnesses[0], _witnesses[1]]);

        var result = DimensionCopyGeometry.InspectCreatedChain(chain, chain, () => (Array.Empty<double>(), whole), _tolerances);

        DimensionCopyStatus expected = accepted ? DimensionCopyStatus.Ready : DimensionCopyStatus.SegmentMismatch;
        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public void CreatedChainIgnoresElevationInLineComparison()
    {
        var elevated = _line with { Start = new XYZ(0, 0, 30) };
        var actual = new DimensionCopyGeometry.ChainGeometry(elevated, _witnesses);

        var result = DimensionCopyGeometry.InspectCreatedChain(_planned, actual, () => (new double[] { 2, 3 }, null), _tolerances);

        Assert.Equal(DimensionCopyStatus.Ready, result.Status);
    }

    [Fact]
    public void CreatedChainPropagatesMeasurementReadFailure()
    {
        Assert.Throws<InvalidOperationException>(() =>
            DimensionCopyGeometry.InspectCreatedChain(_planned, _planned, UnexpectedMeasurementRead, _tolerances));
    }

    private static (IReadOnlyList<double> Segments, double? Whole) UnexpectedMeasurementRead() =>
        throw new InvalidOperationException("Measurements must not be read before geometry is accepted");
}


