using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

public static class ViewGraphicsHelper
{
    public static ElementId? FindSolidFillPatternId(Document document)
    {
        using FilteredElementCollector collector = document.CollectElements().OfClass<FillPatternElement>();
        foreach (FillPatternElement patternElement in collector.Cast<FillPatternElement>())
        {
            using FillPattern pattern = patternElement.GetFillPattern();
            if (pattern.Target == FillPatternTarget.Drafting && pattern.IsSolidFill)
            {
                return patternElement.Id;
            }
        }

        return null;
    }

    public static OverrideGraphicSettings CreateSolidColorOverride(Color color, ElementId? solidFillId)
    {
        var settings = new OverrideGraphicSettings();
        _ = settings.SetProjectionLineColor(color);
        _ = settings.SetCutLineColor(color);
        _ = settings.SetSurfaceForegroundPatternColor(color);
        _ = settings.SetSurfaceBackgroundPatternColor(color);
        _ = settings.SetCutForegroundPatternColor(color);
        _ = settings.SetCutBackgroundPatternColor(color);

        if (solidFillId is not null && solidFillId != ElementId.InvalidElementId)
        {
            _ = settings.SetSurfaceForegroundPatternId(solidFillId);
            _ = settings.SetSurfaceBackgroundPatternId(solidFillId);
            _ = settings.SetCutForegroundPatternId(solidFillId);
            _ = settings.SetCutBackgroundPatternId(solidFillId);
        }

        return settings;
    }

    public static bool ApplyElementOverrides(View view, IEnumerable<ElementId> elementIds, OverrideGraphicSettings overrides)
    {
        if (!view.AreGraphicsOverridesAllowed())
        {
            return false;
        }

        foreach (ElementId elementId in elementIds)
        {
            view.SetElementOverrides(elementId, overrides);
        }

        return true;
    }

    /// <summary>Sets surface transparency on every model category of the view, keeping its other category overrides.</summary>
    public static void SetModelCategoryTransparency(View view, int transparency, ILogger? logger = null)
    {
        try
        {
            using Settings documentSettings = view.Document.Settings;
            using Categories categories = documentSettings.Categories;
            foreach (Category category in categories)
            {
                using Category current = category;
                if (current.CategoryType != CategoryType.Model || !view.IsCategoryOverridable(current.Id))
                {
                    continue;
                }

                using OverrideGraphicSettings settings = view.GetCategoryOverrides(current.Id);
                if (settings.Transparency != transparency)
                {
                    view.SetCategoryOverrides(current.Id, settings.SetSurfaceTransparency(transparency));
                }
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            // Transparency is cosmetic: a view or template that refuses it must not roll back the caller's transaction.
            logger?.LogWarning(ex, "Could not set category transparency on view {ViewName}", view.Name);
        }
    }

    public static void ResetElementOverrides(View view, IEnumerable<ElementId> elementIds)
    {
        if (!view.AreGraphicsOverridesAllowed())
        {
            return;
        }

        Document document = view.Document;
        using var clearOverride = new OverrideGraphicSettings();
        foreach (ElementId elementId in elementIds)
        {
            if (elementId.ToElement<Element>(document) is not null)
            {
                view.SetElementOverrides(elementId, clearOverride);
            }
        }
    }

    public static ParameterFilterElement? FindParameterFilter(Document document, string filterName)
    {
        using FilteredElementCollector collector = document.CollectElements().OfClass<ParameterFilterElement>();
        return collector.Cast<ParameterFilterElement>()
            .FirstOrDefault(item => string.Equals(item.Name, filterName, StringComparison.OrdinalIgnoreCase));
    }

    public static ParameterFilterElement CreateOrUpdateParameterFilter(Document document, string filterName, ICollection<ElementId> categoryIds)
    {
        ParameterFilterElement? existing = FindParameterFilter(document, filterName);
        if (existing is null)
        {
            return ParameterFilterElement.Create(document, filterName, categoryIds);
        }

        existing.ClearRules();
        existing.SetCategories(categoryIds);
        return existing;
    }

    public static bool ApplyFilterOverrides(View view, ElementId filterId, OverrideGraphicSettings overrides, ILogger? logger = null)
    {
        try
        {
            if (!view.IsFilterApplied(filterId))
            {
                view.AddFilter(filterId);
            }

            view.SetFilterVisibility(filterId, true);
#if !REVIT2019
            view.SetIsFilterEnabled(filterId, true);
#endif
            view.SetFilterOverrides(filterId, overrides);
            return true;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            logger?.LogWarning(ex, "Could not apply filter overrides on view {ViewName}", view.Name);
            return false;
        }
    }

    public static void RemoveFilterIfApplied(View view, ElementId filterId, ILogger? logger = null)
    {
        try
        {
            if (view.IsFilterApplied(filterId))
            {
                view.RemoveFilter(filterId);
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            logger?.LogWarning(ex, "Could not remove filter on view {ViewName}", view.Name);
        }
    }

    public static FilterRule CreateStringEqualsRule(ElementId parameterId, string value) =>
#if REVIT2019
        ParameterFilterRuleFactory.CreateEqualsRule(parameterId, value, false);
#else
        ParameterFilterRuleFactory.CreateEqualsRule(parameterId, value);
#endif

    public static bool IsFilterRuleValid(Document document, ISet<ElementId> categoryIds, ElementFilter elementFilter) =>
        ParameterFilterElement.ElementFilterIsAcceptableForParameterFilterElement(document, categoryIds, elementFilter)
        && ParameterFilterElement.AllRuleParametersApplicable(document, categoryIds, elementFilter);
}
