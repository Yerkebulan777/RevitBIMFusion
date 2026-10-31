using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionGroupExecutionTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void GroupsRoundTripAndControlTheirOwnSteps(bool perimeter, bool rooms, bool dimensions)
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "groups.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.PerimeterEnabled = perimeter;
        settings.RoomsEnabled = rooms;
        settings.DimensionsEnabled = dimensions;
        settings.DebugEnabled[DimStep.Finish] = true;
        settings.Shown[DimStep.Finish] = true;
        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(perimeter, loaded.PerimeterEnabled);
        Assert.Equal(rooms, loaded.RoomsEnabled);
        Assert.Equal(dimensions, loaded.DimensionsEnabled);
        Assert.Equal(perimeter, loaded.IsGroupEnabled(DimStep.Contour));
        Assert.Equal(perimeter, loaded.IsGroupEnabled(DimStep.Faces));
        Assert.All(DimensionSettingsCatalog.Stages.Where(stage => stage.Group == StageGroup.Preparation),
            stage => Assert.Equal(perimeter, loaded.IsGroupEnabled(stage.Step)));
        Assert.Equal(rooms, loaded.IsGroupEnabled(DimStep.Finish));
        Assert.Equal(rooms, loaded.IsGroupEnabled(DimStep.CornerJoin));
        Assert.Equal(dimensions, loaded.IsGroupEnabled(DimStep.Creation));
        Assert.Equal(dimensions, loaded.IsGroupEnabled(DimStep.Text));
        Assert.True(loaded.IsGroupEnabled(DimStep.Planning));
        Assert.Equal(perimeter && rooms && dimensions, loaded.ReplaceExistingDimensions);
        Assert.True(loaded.DebugEnabled[DimStep.Finish]);
        Assert.True(loaded.Shown[DimStep.Finish]);
    }

    [Fact]
    public void OlderSettingsDefaultAllGroupsOn()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "old.xml");
        File.WriteAllText(path, "<AutoDimensionAlgorithm />");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.True(settings.PerimeterEnabled);
        Assert.True(settings.RoomsEnabled);
        Assert.True(settings.DimensionsEnabled);
        Assert.True(settings.IsEnabled(DimStep.Dimensions));
        Assert.True(settings.ReplaceExistingDimensions);
    }
}
