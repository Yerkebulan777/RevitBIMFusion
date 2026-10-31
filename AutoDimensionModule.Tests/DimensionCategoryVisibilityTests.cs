using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCategoryVisibilityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RestorePreservesViewAndTemplateSeparately(bool viewHidden, bool templateHidden)
    {
        var id = new ElementId(1);
        var templateId = new ElementId(2);
        var view = new View { Hidden = viewHidden, ViewTemplateId = templateId };
        var template = new View { Hidden = templateHidden };
        view.Document.Elements[templateId] = template;
        DimensionCategoryVisibility saved = DimensionCategoryVisibility.Capture(view, id);

        view.Hidden = false;
        template.Hidden = false;
        saved.Restore();

        Assert.Equal(viewHidden, view.Hidden);
        Assert.Equal(templateHidden, template.Hidden);
    }

    [Fact]
    public void RestoreFailureIsPropagatedForTransactionRollback()
    {
        var view = new View { Hidden = true };
        DimensionCategoryVisibility saved = DimensionCategoryVisibility.Capture(view, new ElementId(1));
        view.Hidden = false;
        view.RejectVisibilityChanges = true;
        Assert.Throws<InvalidOperationException>(saved.Restore);
    }

    [Fact]
    public void UnhideableCategoryDoesNotRequireRestoration()
    {
        var view = new View { CategoryCanBeHidden = false, Hidden = true, RejectVisibilityChanges = true };
        DimensionCategoryVisibility saved = DimensionCategoryVisibility.Capture(view, new ElementId(1));
        saved.Restore();
        Assert.True(view.Hidden);
    }
}
