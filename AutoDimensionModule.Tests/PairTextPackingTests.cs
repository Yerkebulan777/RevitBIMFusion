using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PairTextPackingTests
{
    private static readonly LabelMetrics Metrics = new(0.1, 0.3) { GlyphLift = 0.03 };
    private static readonly PairTextPacking.Frame Frame = new(new LabelPoint(1, 0), new LabelPoint(0, 1), 0);

    [Fact]
    public void SparseChainNeedsOneRowAndHasFullBonuses()
    {
        var result = Evaluate(new PairTextPacking(), [0, 10, 20], Frame, Metrics);
        Assert.Equal(1, result.Rows);
        Assert.Equal(1, result.DensityRows);
    }

    [Fact]
    public void DenseChainSaturatesPastLastRow()
    {
        double[] refs = [.. Enumerable.Range(0, 10).Select(i => i * 0.001)];
        var result = Evaluate(new PairTextPacking(), refs, Frame, Metrics);
        Assert.Equal(LabelLayoutConfig.MaxRows + 1, result.Rows);
        Assert.Equal(-1, result.DensityRows);
    }

    [Fact]
    public void DuplicateReferencesDoNotProduceExtraTexts()
    {
        var result = Evaluate(new PairTextPacking(), [0, 0, 10, 10, 20], Frame, Metrics);
        Assert.Equal(1, result.Rows);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ChainWithoutDistinctReferencesHasNoBonuses(int count)
    {
        double[] references = Enumerable.Repeat(0d, count).ToArray();
        var result = Evaluate(new PairTextPacking(), references, Frame, Metrics);
        Assert.Equal(0, result.Rows);
        Assert.Equal(0, result.DensityRows);
    }

    [Fact]
    public void RowsAreOnlyLogged()
    {
        var merge = new DimLineScore(0, 0, double.PositiveInfinity) with { DensityRows = 0.5 };
        Assert.Equal(2, merge.Total);
        Assert.Contains("; rows=0.5 (not in total)", merge.FormatFactors());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void RowScaleDropsHalfPerRowToMinusOne(int rows)
    {
        int referenceCount = rows;
        double[] refs = [-10, .. Enumerable.Range(0, referenceCount).Select(i => i * 0.01), 10];
        var result = Evaluate(new PairTextPacking(), refs, Frame, Metrics);

        Assert.Equal(rows, result.Rows);
        double expectedDensity = rows >= 5 ? -1 : 1 - (rows - 1) / 2.0;
        Assert.Equal(expectedDensity, result.DensityRows);
    }

    private static PairTextPacking.Result Evaluate(PairTextPacking scorer, IReadOnlyList<double> references, PairTextPacking.Frame frame, LabelMetrics metrics)
        => scorer.PackTextRows(references, frame, metrics, Enumerable.Repeat(3, Math.Max(0, references.Count - 1)).ToArray());
}
