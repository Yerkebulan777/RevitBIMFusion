using Autodesk.Revit.DB;
using AutoDimensionModule.Pipeline;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCategoryVisibilityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplySetsBothStatesAndRunCanRestoreThem(bool shown)
    {
        var id = new ElementId(1);
        var view = new View { Hidden = true, ViewTemplateId = new ElementId(2) };
        var template = new View();
        view.Document.Elements[view.ViewTemplateId] = template;
        var saved = new DimensionCategoryVisibility(view, id);

        saved.SetShown(shown);

        Assert.Equal(!shown, view.Hidden);
        Assert.Equal(!shown, template.Hidden);
        string state = shown ? "visible" : "hidden";
        Assert.Equal($"15 Dimensions: {state} (view {state}, template {state}).", new DimensionCategoryVisibility(view, id).Describe());
        saved.Restore();
        Assert.True(view.Hidden);
        Assert.False(template.Hidden);
    }

    [Fact]
    public void ApplyFailsWhenHidingIsUnavailable()
    {
        var view = new View { CategoryCanBeHidden = false };
        var saved = new DimensionCategoryVisibility(view, new ElementId(1));
        Assert.False(saved.CanChange);
        Assert.Throws<InvalidOperationException>(() => saved.SetShown(false));
    }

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
        DimensionCategoryVisibility saved = new(view, id);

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
        DimensionCategoryVisibility saved = new(view, new ElementId(1));
        view.Hidden = false;
        view.RejectVisibilityChanges = true;
        Assert.Throws<InvalidOperationException>(saved.Restore);
    }

    [Fact]
    public void UnhideableCategoryDoesNotRequireRestoration()
    {
        var view = new View { CategoryCanBeHidden = false, Hidden = true, RejectVisibilityChanges = true };
        DimensionCategoryVisibility saved = new(view, new ElementId(1));
        saved.Restore();
        Assert.True(view.Hidden);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void CategoryIsShownOnlyWhenNeitherViewNorTemplateHidesIt(bool viewHidden, bool templateHidden, bool expected)
    {
        var templateId = new ElementId(2);
        var view = new View { Hidden = viewHidden, ViewTemplateId = templateId };
        view.Document.Elements[templateId] = new View { Hidden = templateHidden };

        Assert.Equal(expected, new DimensionCategoryVisibility(view, new ElementId(1)).IsShown);
    }

    [Fact]
    public void ViewWithoutTemplateIsShownUnlessItHidesTheCategory()
    {
        var shown = new View { Hidden = false };
        var hidden = new View { Hidden = true };

        Assert.True(new DimensionCategoryVisibility(shown, new ElementId(1)).IsShown);
        Assert.False(new DimensionCategoryVisibility(hidden, new ElementId(1)).IsShown);
    }

    [Fact]
    public void CategoryIsShownWhereItCannotBeHidden()
    {
        var templateId = new ElementId(2);
        var view = new View { Hidden = true, CategoryCanBeHidden = false, ViewTemplateId = templateId };
        view.Document.Elements[templateId] = new View { Hidden = true, CategoryCanBeHidden = false };

        Assert.True(new DimensionCategoryVisibility(view, new ElementId(1)).IsShown);
    }
}
