using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyDuplicateTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;
    private static readonly CopyChainSignature _planned = new([1, 2], [1, 3], 5);
    private static readonly CopyChainSignature _same = new([1, 2], [1, 3], 5);
    private static readonly CopyChainSignature _different = new([1, 2], [1, 3.5], 5);

    [Fact]
    public void SameSourceAndSameGeometryIsAlreadyPresent() =>
        Assert.Equal(
            DimensionCopyStatus.AlreadyPresent,
            DimensionCopyDuplicateDetector.Classify(_planned, _same, "source", "source", _tolerances));

    [Fact]
    public void SameSourceButDifferentGeometryIsOutdatedCopy() =>
        Assert.Equal(
            DimensionCopyStatus.OutdatedCopy,
            DimensionCopyDuplicateDetector.Classify(_planned, _different, "source", "source", _tolerances));

    [Fact]
    public void ForeignIdenticalChainIsExistingEquivalent() =>
        Assert.Equal(
            DimensionCopyStatus.ExistingEquivalent,
            DimensionCopyDuplicateDetector.Classify(_planned, _same, existingSource: null, "source", _tolerances));

    [Fact]
    public void ForeignDifferentChainIsNotADuplicate() =>
        Assert.Null(DimensionCopyDuplicateDetector.Classify(_planned, _different, existingSource: null, "source", _tolerances));

    [Fact]
    public void UnreadableForeignDimensionIsIgnored() =>
        Assert.Null(DimensionCopyDuplicateDetector.Classify(_planned, existing: null, existingSource: null, "source", _tolerances));

    [Fact]
    public void OwnProvenanceWithoutReadableGeometryIsAlreadyPresent() =>
        Assert.Equal(
            DimensionCopyStatus.AlreadyPresent,
            DimensionCopyDuplicateDetector.Classify(_planned, existing: null, "source", "source", _tolerances));
}
