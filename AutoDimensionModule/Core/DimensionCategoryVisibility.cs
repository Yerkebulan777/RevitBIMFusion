using Autodesk.Revit.DB;

namespace AutoDimensionModule.Core;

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
