using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyDuplicateTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;
    private static readonly CopyChainSignature _planned = new([1, 2], [1, 3], 5);
    private static readonly CopyChainSignature _same = new([1, 2], [1, 3], 5);
    private static readonly CopyChainSignature _different = new([1, 2], [1, 4.5], 5);
    private static readonly CopySpan _span = new(new CopyLinePlan(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 5), 1, 3);
    private static readonly CopySpan _nearby = new(new CopyLinePlan(new XYZ(0, UnitManager.MmToFoot(900), 0), new XYZ(1, 0, 0), 5), 1, 3);

    [Fact]
    public void SameSourceAndSameGeometryIsAlreadyPresent() =>
        AssertDuplicate(DimensionCopyStatus.AlreadyPresent, 11, new CopyExistingChain(11, "source", _same, null));

    [Fact]
    public void SameSourceButDifferentGeometryIsOutdatedCopy() =>
        AssertDuplicate(DimensionCopyStatus.OutdatedCopy, 11, new CopyExistingChain(11, "source", _different, null));

    [Fact]
    public void ForeignIdenticalChainWithoutSpanIsIgnored() =>
        AssertDuplicate(null, 0, new CopyExistingChain(11, null, _same, null));

    [Fact]
    public void ForeignDifferentChainWithoutSpanIsIgnored() =>
        AssertDuplicate(null, 0, new CopyExistingChain(11, null, _different, null));

    [Fact]
    public void UnreadableForeignDimensionWithoutSpanIsIgnored() =>
        AssertDuplicate(null, 0, new CopyExistingChain(11, null, null, null));

    [Fact]
    public void OwnProvenanceWithoutReadableGeometryIsAlreadyPresent() =>
        AssertDuplicate(DimensionCopyStatus.AlreadyPresent, 11, new CopyExistingChain(11, "source", null, null));

    [Theory]
    [InlineData("other")]
    [InlineData("SOURCE")]
    public void DifferentProvenanceWithoutSpanIsIgnored(string source) =>
        AssertDuplicate(null, 0, new CopyExistingChain(11, source, _same, null));

    [Fact]
    public void NoExistingDimensionsHasNoDuplicate() =>
        AssertDuplicate(null, 0);

    [Fact]
    public void ForeignDimensionOnSameLineIsAlreadyPresent() =>
        AssertDuplicate(DimensionCopyStatus.AlreadyPresent, 11, new CopyExistingChain(11, null, _different, _span));

    [Fact]
    public void SameLineOverridesOutdatedProvenance() =>
        AssertDuplicate(DimensionCopyStatus.AlreadyPresent, 11, new CopyExistingChain(11, "source", _different, _span));

    [Fact]
    public void ForeignNearbyDimensionPreventsCopy() =>
        AssertDuplicate(DimensionCopyStatus.NearbyExisting, 11, new CopyExistingChain(11, null, null, _nearby));

    [Fact]
    public void DistantForeignDimensionDoesNotPreventCopy()
    {
        var distant = new CopySpan(new CopyLinePlan(new XYZ(0, UnitManager.MmToFoot(1100), 0), new XYZ(1, 0, 0), 5), 1, 3);

        AssertDuplicate(null, 0, new CopyExistingChain(11, null, _same, distant));
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 2, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 0)]
    public void AlreadyPresentWinsRegardlessOfCandidateOrder(int first, int second, int third)
    {
        CopyExistingChain[] existing =
        [
            new(11, null, null, _nearby),
            new(22, "source", _different, null),
            new(33, null, null, _span),
        ];

        AssertDuplicate(DimensionCopyStatus.AlreadyPresent, 33, existing[first], existing[second], existing[third]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutdatedCopyWinsOverNearbyRegardlessOfCandidateOrder(bool reverse)
    {
        CopyExistingChain[] existing = [new(11, null, null, _nearby), new(22, "source", _different, _nearby)];
        if (reverse)
        {
            Array.Reverse(existing);
        }

        AssertDuplicate(DimensionCopyStatus.OutdatedCopy, 22, existing);
    }

    [Fact]
    public void EqualPriorityKeepsFirstCandidateId()
    {
        AssertDuplicate(DimensionCopyStatus.AlreadyPresent, 22, new CopyExistingChain(22, null, null, _span), new CopyExistingChain(11, "source", _same, null));
        AssertDuplicate(DimensionCopyStatus.OutdatedCopy, 22, new CopyExistingChain(22, "source", _different, null), new CopyExistingChain(11, "source", _different, null));
        AssertDuplicate(DimensionCopyStatus.NearbyExisting, 22, new CopyExistingChain(22, null, null, _nearby), new CopyExistingChain(11, null, null, _nearby));
    }

    private static void AssertDuplicate(DimensionCopyStatus? expectedStatus, long expectedId, params CopyExistingChain[] existing)
    {
        DimensionCopyStatus? status = DimensionCopyDuplicateDetector.FindDuplicate(_planned, "source", _span, existing, _tolerances, out long dimensionId);

        Assert.Equal(expectedStatus, status);
        Assert.Equal(expectedId, dimensionId);
    }
}
