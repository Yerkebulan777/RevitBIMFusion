using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed class ClashElementColorizer
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashElementColorizer>();
    private (Document Document, ElementId ViewId, ElementId[] LocalIds)? _previousLocalOverrides;

    public void Apply(Document document, View3D view, IReadOnlyList<Element> localElements, IReadOnlyList<Element> linkedElements)
    {
        ElementId? solidFillId = ViewGraphicsHelper.FindSolidFillPatternId(document);
        ResetPreviousLocalOverrides(document);

        if (localElements.Count > 0)
        {
            ElementId[] localIds = localElements.Select(element => element.Id).ToArray();
            using var green = new Color(0, 180, 0);
            using OverrideGraphicSettings greenOverride = ViewGraphicsHelper.CreateSolidColorOverride(green, solidFillId);
            if (ViewGraphicsHelper.ApplyElementOverrides(view, localIds, greenOverride))
            {
                _previousLocalOverrides = (document, view.Id, localIds);
            }
        }

        ApplyLinkedElementFilter(document, view, linkedElements, solidFillId);
    }

    private void ResetPreviousLocalOverrides(Document document)
    {
        if (_previousLocalOverrides is not { } previous)
        {
            return;
        }

        _previousLocalOverrides = null;
        if (!previous.Document.IsValidObject || !previous.Document.Equals(document))
        {
            return;
        }

        if (previous.ViewId.ToElement<View>(document) is { } previousView)
        {
            ViewGraphicsHelper.ResetElementOverrides(previousView, previous.LocalIds);
        }
    }

    private static void ApplyLinkedElementFilter(Document document, View3D view, IReadOnlyList<Element> linkedElements, ElementId? solidFillId)
    {
        string filterName = ClashLinkFilterName.Build(document.Application.Username);
        if (linkedElements.Count == 0)
        {
            if (ViewGraphicsHelper.FindParameterFilter(document, filterName) is { } existing)
            {
                ViewGraphicsHelper.RemoveFilterIfApplied(view, existing.Id, _logger);
            }
            return;
        }

        Element linkedElement = linkedElements[0];
        if (linkedElement.Category is not { } category
            || !ParameterFilterUtilities.GetAllFilterableCategories().Contains(category.Id))
        {
            if (ViewGraphicsHelper.FindParameterFilter(document, filterName) is { } existing)
            {
                ViewGraphicsHelper.RemoveFilterIfApplied(view, existing.Id, _logger);
            }
            _logger.LogWarning("Linked clash element {ElementId} category cannot be filtered on view {ViewName}",
                ElementIdHelper.GetRaw(linkedElement.Id), view.Name);
            return;
        }

        ElementId[] categoryIds = [category.Id];
        ParameterFilterElement filter = ViewGraphicsHelper.CreateOrUpdateParameterFilter(document, filterName, categoryIds);
        List<ElementFilter> rules = BuildLinkedElementRules(document, filter, linkedElement, categoryIds);
        try
        {
            if (rules.Count == 0)
            {
                ViewGraphicsHelper.RemoveFilterIfApplied(view, filter.Id, _logger);
                _logger.LogWarning("No filterable rules found for linked clash element {ElementId} on view {ViewName}",
                    ElementIdHelper.GetRaw(linkedElement.Id), view.Name);
                return;
            }

            if (rules.Count == 1)
            {
                filter.SetElementFilter(rules[0]);
            }
            else
            {
                using var combined = new LogicalAndFilter(rules);
                filter.SetElementFilter(combined);
            }
        }
        finally
        {
            foreach (ElementFilter ruleFilter in rules)
            {
                ruleFilter.Dispose();
            }
        }

        using var red = new Color(220, 0, 0);
        using OverrideGraphicSettings redOverride = ViewGraphicsHelper.CreateSolidColorOverride(red, solidFillId);
        _ = ViewGraphicsHelper.ApplyFilterOverrides(view, filter.Id, redOverride, _logger);
    }

    private static List<ElementFilter> BuildLinkedElementRules(Document document, ParameterFilterElement filter, Element linkedElement, ElementId[] categoryIds)
    {
        var rules = new List<ElementFilter>();
        var filterableParameters = new HashSet<ElementId>(ParameterFilterUtilities.GetFilterableParametersInCommon(document, categoryIds));

        if (linkedElement.GetTypeId().ToElement<ElementType>(linkedElement.Document) is { } elementType)
        {
            if (!string.IsNullOrEmpty(elementType.Name))
            {
                TryAddStringRule(filter, new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME), elementType.Name, rules);
            }
            if (!string.IsNullOrEmpty(elementType.FamilyName))
            {
                TryAddStringRule(filter, new ElementId(BuiltInParameter.ALL_MODEL_FAMILY_NAME), elementType.FamilyName, rules);
            }
        }

        foreach (Parameter param in linkedElement.Parameters.Cast<Parameter>())
        {
            if (ElementIdHelper.GetRaw(param.Id) >= 0 || !filterableParameters.Contains(param.Id) || !param.HasValue)
            {
                continue;
            }

            if (param.StorageType == StorageType.Double)
            {
                double value = param.AsDouble();
                if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
                {
                    continue;
                }

                double delta = Math.Max(Math.Abs(value / 1000.0), 1e-5);
                using FilterRule lowerRule = ParameterFilterRuleFactory.CreateGreaterOrEqualRule(param.Id, value - delta, 1e-6);
                using FilterRule upperRule = ParameterFilterRuleFactory.CreateLessOrEqualRule(param.Id, value + delta, 1e-6);
                var lowerFilter = new ElementParameterFilter(lowerRule);
                var upperFilter = new ElementParameterFilter(upperRule);
                if (ViewGraphicsHelper.IsFilterRuleValid(filter, lowerFilter) && ViewGraphicsHelper.IsFilterRuleValid(filter, upperFilter))
                {
                    rules.Add(lowerFilter);
                    rules.Add(upperFilter);
                }
                else
                {
                    lowerFilter.Dispose();
                    upperFilter.Dispose();
                }
            }
            else if (param.StorageType == StorageType.String)
            {
                string? text = param.AsString();
                if (!string.IsNullOrEmpty(text))
                {
                    TryAddStringRule(filter, param.Id, text, rules);
                }
            }
        }

        return rules;
    }

    private static void TryAddStringRule(ParameterFilterElement filter, ElementId parameterId, string value, List<ElementFilter> rules)
    {
        using FilterRule rule = ViewGraphicsHelper.CreateStringEqualsRule(parameterId, value);
        var candidate = new ElementParameterFilter(rule);
        if (ViewGraphicsHelper.IsFilterRuleValid(filter, candidate))
        {
            rules.Add(candidate);
        }
        else
        {
            candidate.Dispose();
        }
    }
}
