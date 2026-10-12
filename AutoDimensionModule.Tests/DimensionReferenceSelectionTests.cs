using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionReferenceSelectionTests
{
    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)]
    [InlineData(false, 0, false)]
    [InlineData(false, 1, false)]
    public void FallbackRequiresPerpendicularOnlyAndFewerThanTwoFaces(bool perpendicularOnly, int primaryCount, bool expectedFallback)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = perpendicularOnly,
            StrippedIds = [2, 3],
        };
        var calls = new List<long[]>();
        List<string> Collect(IReadOnlyList<long> ids)
        {
            calls.Add([.. ids]);
            List<string> faces = ids.Contains(3) ? ["a", "b"] : [.. Enumerable.Repeat("a", primaryCount)];
            return faces;
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.Collect(line, [1, 2], Collect);
        int expectedCalls = expectedFallback ? 2 : 1;
        long[] expectedIds = expectedFallback ? [1, 2, 3] : [1, 2];
        int expectedFaces = expectedFallback ? 2 : primaryCount;

        Assert.Equal(expectedFallback, selected.UsesParallelFallback);
        Assert.Equal(expectedCalls, calls.Count);
        Assert.Equal(expectedIds, selected.Ids);
        Assert.Equal(expectedFaces, selected.Faces.Count);
    }

    [Fact]
    public void NoStrippedIdsKeepsPrimaryFaces()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []) { PerpendicularOnly = true };
        int calls = 0;
        List<string> Collect(IReadOnlyList<long> ids)
        {
            Assert.Equal([1], ids);
            calls++;
            return ["a"];
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.Collect(line, [1], Collect);

        Assert.False(selected.UsesParallelFallback);
        Assert.Equal(1, calls);
        Assert.Equal(["a"], selected.Faces);
    }

    [Fact]
    public void UniqueFallbackFacePreventsFalseFullDuplicate()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        List<string> Collect(IReadOnlyList<long> ids)
        {
            List<string> faces = ids.Contains(2) ? ["a", "unique"] : ["a"];
            return faces;
        }
        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.Collect(line, [1], Collect);
        long[][] ids = [[.. selected.Ids], [1]];
        string[][] faces = [[.. selected.Faces], ["a"]];
        var (counts, _) = ReferenceLedger.CountSharedDuplicates(ids, faces);
        DimLine marked = line with { DuplicateFaces = counts[0], ReferenceFaceCount = selected.Faces.Count };

        Assert.True(selected.UsesParallelFallback);
        Assert.False(marked.AllFacesDuplicated);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void FallbackIdsAndFacesAllowFullDuplicate(int primaryCount)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        List<string> Collect(IReadOnlyList<long> ids)
        {
            List<string> faces = ids.Contains(2) ? ["a", "b"] : [.. Enumerable.Repeat("a", primaryCount)];
            return faces;
        }
        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.Collect(line, [1], Collect);
        long[][] ids = [[.. selected.Ids], [2]];
        string[][] faces = [[.. selected.Faces], ["a", "b"]];
        var (counts, _) = ReferenceLedger.CountSharedDuplicates(ids, faces);
        DimLine marked = line with { DuplicateFaces = counts[0], ReferenceFaceCount = selected.Faces.Count };

        Assert.True(selected.UsesParallelFallback);
        Assert.True(marked.AllFacesDuplicated);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void SuppliedPrimaryFacesAreNotCollectedAgain(int primaryCount, int expectedCalls)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        List<string> primaryFaces = [.. Enumerable.Repeat("a", primaryCount)];
        int calls = 0;
        List<string> Collect(IReadOnlyList<long> ids)
        {
            Assert.Equal([1, 2], ids);
            calls++;
            return ["a", "b"];
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.Collect(line, [1], Collect, primaryFaces);

        Assert.Equal(expectedCalls, calls);
        bool expectedFallback = primaryCount < 2;
        Assert.Equal(expectedFallback, selected.UsesParallelFallback);
        if (!expectedFallback)
        {
            Assert.Same(primaryFaces, selected.Faces);
        }
    }

    [Fact]
    public void SuppliedEmptyFacesWithoutFallbackStayEmptyWithoutCollection()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []);
        var primaryFaces = new List<string>();
        List<string> Collect(IReadOnlyList<long> ids)
        {
            string requested = string.Join(",", ids);
            string message = "Первичные грани уже собраны: повторный обход не нужен, Id=" + requested;
            Assert.Fail(message);
            return [];
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.Collect(line, [1], Collect, primaryFaces);

        Assert.Same(primaryFaces, selected.Faces);
        Assert.Empty(selected.Faces);
        Assert.False(selected.UsesParallelFallback);
    }
}
