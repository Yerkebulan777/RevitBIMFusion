using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelClassifierTests
{
    [Fact]
    public void EqualityToFitThresholdDistinguishesFitCategoriesFromShorts()
    {
        LayoutLabel fitLong = Label(0, length: UnitManager.MmToFoot(3000), width: 3);
        LayoutLabel fitMedium = Label(0, length: 3, width: 3);
        LayoutLabel shorter = Label(1, length: 2.999, width: 3);
        Assert.True(LabelClassifier.FitsOnSegment(fitLong));
        Assert.True(LabelClassifier.FitsOnSegment(fitMedium));
        Assert.False(LabelClassifier.FitsOnSegment(shorter));
        Assert.Equal(LabelKind.FitLong, LabelClassifier.ClassifyLabels([fitLong])[0].Kind);
        Assert.Equal(LabelKind.FitMedium, LabelClassifier.ClassifyLabels([fitMedium])[0].Kind);
        Assert.Equal(LabelKind.ChainEndShort, LabelClassifier.ClassifyLabels([shorter])[0].Kind);
    }

    [Fact]
    public void SingleShortAllowsBothAlongDirections()
    {
        LabelRole role = LabelClassifier.ClassifyLabels([Label(0, length: 1)])[0];
        Assert.Equal(LabelKind.ChainEndShort, role.Kind);
        Assert.Equal(AlongDirection.Both, role.Directions);
    }

    [Fact]
    public void ChainEndsAndInteriorsFollowFiveCategoryRules()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 10),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.ChainEndShort, roles[0].Kind);
        Assert.Equal(AlongDirection.Negative, roles[0].Directions);
        Assert.Equal(LabelKind.IsolatedShort, roles[1].Kind);
        Assert.Equal(AlongDirection.Positive, roles[1].LineDirections);
        Assert.Equal(2, roles[1].PositiveLineNeighborIndex);
        Assert.Equal(LabelKind.FitLong, roles[2].Kind);
        Assert.Equal(LabelKind.IsolatedShort, roles[3].Kind);
        Assert.Equal(AlongDirection.Negative, roles[3].LineDirections);
        Assert.Equal(2, roles[3].NegativeLineNeighborIndex);
        Assert.Equal(LabelKind.ChainEndShort, roles[4].Kind);
        Assert.Equal(AlongDirection.Positive, roles[4].Directions);
    }

    [Fact]
    public void ThreeShortChainClassifiesEndsAsChainEndAndMiddleAsIsolated()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.ChainEndShort, roles[0].Kind);
        Assert.Equal(LabelKind.IsolatedShort, roles[1].Kind);
        Assert.Equal(LabelKind.ChainEndShort, roles[2].Kind);
    }

    [Fact]
    public void ContiguousInteriorShortsBecomeRowShortAndSplitAtCenter()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 1),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.ChainEndShort, roles[0].Kind);
        Assert.Equal(AlongDirection.Negative, roles[0].Directions);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(AlongDirection.Negative, roles[1].Preferred);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
        Assert.Equal(LabelKind.RowShort, roles[3].Kind);
        Assert.Equal(AlongDirection.Positive, roles[3].Preferred);
        Assert.Equal(LabelKind.ChainEndShort, roles[4].Kind);
        Assert.Equal(AlongDirection.Positive, roles[4].Directions);
    }

    [Fact]
    public void IsolatedShortHeadsTowardLineCenter()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 10),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 5),
            Label(3, sequence: 3, length: 10),
        ];
        Assert.Equal(LabelKind.IsolatedShort, LabelClassifier.ClassifyLabels(chain)[1].Kind);
        Assert.Equal(AlongDirection.Positive, LabelClassifier.ClassifyLabels(chain)[1].Preferred);
    }

    [Theory]
    [InlineData(2999.999, true)]
    [InlineData(3000.0, true)]
    [InlineData(3000.001, true)]
    [InlineData(2999.6, true)]
    [InlineData(2999.4, false)]
    public void LineNeighborLengthIsComparedRoundedToMillimetre(double neighborMm, bool onLine)
    {
        double neighbor = UnitManager.MmToFoot(neighborMm);
        LabelRole[] edge = LabelClassifier.ClassifyLabels(
        [
            Label(0, sequence: 0, length: 0.1, width: 0.5),
            Label(1, sequence: 1, length: neighbor, width: 0.5),
            Label(2, sequence: 2, length: 0.1, width: 0.5),
            Label(3, sequence: 3, length: 0.1, width: 0.5),
            Label(4, sequence: 4, length: 0.1, width: 0.5),
        ]);
        LabelRole[] single = LabelClassifier.ClassifyLabels(
        [
            Label(0, sequence: 0, length: neighbor, width: 0.5),
            Label(1, sequence: 1, length: 0.1, width: 0.5),
            Label(2, sequence: 2, length: 1, width: 0.5),
        ]);

        Assert.Equal(LabelKind.RowShort, edge[2].Kind);
        Assert.Equal(onLine ? AlongDirection.Negative : AlongDirection.None, edge[2].LineDirections);
        Assert.Equal(LabelKind.IsolatedShort, single[1].Kind);
        Assert.Equal(onLine ? AlongDirection.Negative : AlongDirection.None, single[1].LineDirections);
    }

    private static LayoutLabel Label(int id, double length, double width = 3, int sequence = 0, double x = double.NaN) =>
        Label(id, chainId: 0, sequence, length, width, x);

    private static LayoutLabel Label(int id, int chainId, int sequence, double length, double width = 3, double x = double.NaN)
    {
        var origin = new LabelPoint(double.IsNaN(x) ? sequence : x, 0);
        return new LayoutLabel(id, chainId, sequence, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), width, 1);
    }
}
