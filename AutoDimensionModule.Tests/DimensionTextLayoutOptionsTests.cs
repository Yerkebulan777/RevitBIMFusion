using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextLayoutOptionsTests
{
    [Fact]
    public void DefaultsMatchSectionDefaultsAndConvertToFeet()
    {
        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(new PlanDimensionSettings.TextLayoutSettings(), logger: null);

        Assert.Equal(DimensionTextLayoutEngine.Exact, options.Engine);
        Assert.Equal(UnitManager.MmToFoot(1), options.EpsilonFt);
        Assert.Equal([0], options.FitSlots);
        Assert.Equal(FitObstaclePolicy.Leader, options.FitObstaclePolicy);
        Assert.Equal([2, -2, 4, -4, 6], options.PerpLevels);
        Assert.False(options.TerminalAllowPerp);
        Assert.Equal(RowAlongRule.EdgeRanks, options.RowAlongRule);
        Assert.Equal(AlongShiftModuleMode.Formula, options.AlongShiftModuleMode);
        Assert.Equal(UnitManager.MmToFoot(600), options.AlongShiftModuleFixedFt);
        Assert.Equal(LeaderSide.Auto, options.LeaderSide);
        Assert.Equal(1.0, options.LeaderColumnGap);
        Assert.Equal(0.5, options.CellGap);
        Assert.Equal(6, options.LeaderMaxCells);
        Assert.Equal(40, options.MaxRunSize);
        Assert.Equal(1, options.PerpWeight);
        Assert.Equal(1, options.AlongWeight);
        Assert.Equal(2, options.LeaderWeight);
    }

    [Theory]
    [InlineData(new[] { 1 })]                 // полоса касается inline (первый ряд — не ближе 2·h)
    [InlineData(new[] { 1, -1 })]             // полосы касаются inline и друг друга
    [InlineData(new[] { 2, 2 })]              // дубликат уровня — полосы совпадают
    [InlineData(new[] { 2, 3 })]              // соседние полосы касаются
    [InlineData(new[] { 0 })]                 // нулевой уровень = inline
    public void InvalidRowLevelsAreRejectedByI1(int[] levels)
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { PerpLevels = [.. levels] };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(Default().PerpLevels, options.PerpLevels);
    }

    [Fact]
    public void EmptyRowLevelsAreRejectedByI1()
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { PerpLevels = [] };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(Default().PerpLevels, options.PerpLevels);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    public void NonPositiveLeaderColumnGapIsRejectedByI2(double gap)
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { LeaderColumnGap = gap };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(1.0, options.LeaderColumnGap);
    }

    [Fact]
    public void NegativeCellGapIsRejectedByI2()
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { CellGap = -0.1 };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(0.5, options.CellGap);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void RunSizesBelowOneAreRejectedByI3(int maxRunSize)
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { MaxRunSize = maxRunSize };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(40, options.MaxRunSize);
    }

    [Fact]
    public void ZeroLeaderCellsAreRejectedByI3()
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { LeaderMaxCells = 0 };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(6, options.LeaderMaxCells);
    }

    [Fact]
    public void NegativeWeightIsRejectedByI3()
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings { AlongWeight = -1 };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(Default().AlongWeight, options.AlongWeight);
    }

    [Fact]
    public void FixedModuleRequiresPositiveValue()
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings
        {
            AlongShiftModuleMode = AlongShiftModuleMode.Fixed,
            AlongShiftModuleFixed = 0,
        };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(AlongShiftModuleMode.Formula, options.AlongShiftModuleMode);
    }

    [Fact]
    public void ValidConfigurationIsConvertedMmToFeet()
    {
        var settings = new PlanDimensionSettings.TextLayoutSettings
        {
            Engine = DimensionTextLayoutEngine.FirstFit,
            Epsilon = 5,
            FitSlots = [1, -1, 3],
            PerpLevels = [2, -2, 4],
            TerminalAllowPerp = true,
            RowAlongRule = RowAlongRule.RunCenter,
            AlongShiftModuleMode = AlongShiftModuleMode.Fixed,
            AlongShiftModuleFixed = 300,
            LeaderSide = LeaderSide.Outward,
            LeaderColumnGap = 2,
            CellGap = 0.25,
            LeaderMaxCells = 3,
            MaxRunSize = 10,
            PerpWeight = 3,
            AlongWeight = 0,
            LeaderWeight = 7,
        };

        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(settings, logger: null);

        Assert.Equal(DimensionTextLayoutEngine.FirstFit, options.Engine);
        Assert.Equal(UnitManager.MmToFoot(5), options.EpsilonFt);
        Assert.Equal([1, -1, 3], options.FitSlots);
        Assert.Equal([2, -2, 4], options.PerpLevels);
        Assert.True(options.TerminalAllowPerp);
        Assert.Equal(RowAlongRule.RunCenter, options.RowAlongRule);
        Assert.Equal(UnitManager.MmToFoot(300), options.AlongShiftModuleFixedFt);
        Assert.Equal(LeaderSide.Outward, options.LeaderSide);
        Assert.Equal(2.0, options.LeaderColumnGap);
        Assert.Equal(0.25, options.CellGap);
        Assert.Equal(3, options.LeaderMaxCells);
        Assert.Equal(10, options.MaxRunSize);
        Assert.Equal(3, options.PerpWeight);
        Assert.Equal(0, options.AlongWeight);
        Assert.Equal(7, options.LeaderWeight);
    }

    [Fact]
    public void MissingSectionFallsBackToDefaults()
    {
        DimensionTextLayoutOptions options = DimensionTextLayoutOptions.Create(null, logger: null);

        Assert.Equal(Default(), options);
    }

    private static DimensionTextLayoutOptions Default() => DimensionTextLayoutOptions.Default;
}