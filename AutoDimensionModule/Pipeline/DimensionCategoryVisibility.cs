using Autodesk.Revit.DB;

namespace AutoDimensionModule.Pipeline;

internal sealed class DimensionCategoryVisibility
{
    private readonly View _view;
    private readonly View? _template;
    private readonly ElementId _categoryId;
    private readonly bool? _viewHidden;
    private readonly bool? _templateHidden;

    internal DimensionCategoryVisibility(View view, ElementId categoryId)
    {
        _view = view;
        _template = view.Document.GetElement(view.ViewTemplateId) as View;
        _categoryId = categoryId;
        _viewHidden = Read(view);
        _templateHidden = Read(_template);
    }

    // Hidden in the view or in its template; a view that cannot hide the category never hides it.
    internal bool IsShown => _viewHidden != true && _templateHidden != true;

    internal bool CanChange => _viewHidden.HasValue || _templateHidden.HasValue;

    internal bool Matches(bool shown) => (CanChange || shown)
        && (_viewHidden is null || _viewHidden == !shown)
        && (_templateHidden is null || _templateHidden == !shown);

    internal bool Matches(DimensionCategoryVisibility saved) =>
        _viewHidden == saved._viewHidden && _templateHidden == saved._templateHidden;

    internal string Describe() =>
        $"15 Dimensions: {(IsShown ? "visible" : "hidden")} (view {State(_viewHidden)}, template {State(_templateHidden)}).";

    private static string State(bool? hidden) => hidden switch
    {
        true => "hidden",
        false => "visible",
        null => "n/a",
    };

    internal void SetShown(bool shown)
    {
        bool? templateHidden = _templateHidden.HasValue ? !shown : null;
        bool? viewHidden = _viewHidden.HasValue ? !shown : null;
        Restore(_template, templateHidden);
        Restore(_view, viewHidden);
        if ((!CanChange && !shown) || Read(_template) != templateHidden || Read(_view) != viewHidden)
        {
            throw new InvalidOperationException("Could not set dimension category visibility.");
        }
    }

    internal void Restore()
    {
        Restore(_template, _templateHidden);
        Restore(_view, _viewHidden);
        if (Read(_template) != _templateHidden || Read(_view) != _viewHidden)
        {
            throw new InvalidOperationException("Could not restore dimension category visibility.");
        }
    }

    private bool? Read(View? view) => view is not null && view.CanCategoryBeHidden(_categoryId)
        ? view.GetCategoryHidden(_categoryId) : null;

    private void Restore(View? view, bool? hidden)
    {
        if (view is not null && hidden.HasValue && Read(view) != hidden)
        {
            view.SetCategoryHidden(_categoryId, hidden.Value);
        }
    }
}
