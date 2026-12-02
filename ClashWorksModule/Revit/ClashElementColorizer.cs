using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed class ClashElementColorizer
{
    internal readonly record struct ColorizeResult(ElementId ViewId, ElementId[] LocalIds, bool LocalApplied, bool LinkedColorFailed);

    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashElementColorizer>();
    private const int SurroundingTransparency = 50;
    // Transparency 0 means "not overridden" and would let the category transparency through; 1% looks opaque.
    private const int ClashElementTransparency = 1;
    private readonly Dictionary<Document, (ElementId ViewId, ElementId[] LocalIds)> _previousLocalOverrides = [];

    public ColorizeResult Apply(Document document, View3D view, IReadOnlyList<Element> localElements, Element? linkedElement)
    {
        ElementId? solidFillId = ViewGraphicsHelper.FindSolidFillPatternId(document);
        ResetPreviousLocalOverrides(document);
        // Category overrides also reach linked elements shown "By host view"; element and filter overrides below win over them.
        ViewGraphicsHelper.SetModelCategoryTransparency(view, SurroundingTransparency, _logger);

        ElementId[] localIds = [];
        bool localApplied = false;
        if (localElements.Count > 0)
        {
            localIds = localElements.Select(element => element.Id).ToArray();
            using var green = new Color(0, 180, 0);
            using OverrideGraphicSettings greenOverride = ViewGraphicsHelper.CreateSolidColorOverride(green, solidFillId);
            _ = greenOverride.SetSurfaceTransparency(ClashElementTransparency);
            localApplied = ViewGraphicsHelper.ApplyElementOverrides(view, localIds, greenOverride);
        }

        bool linkedApplied = ApplyLinkedElementFilter(document, view, linkedElement, solidFillId);
        return new ColorizeResult(view.Id, localIds, localApplied, linkedElement is not null && !linkedApplied);
    }

    public void CommitApplied(Document document, ColorizeResult result)
    {
        foreach (Document stale in _previousLocalOverrides.Keys.Where(doc => !doc.IsValidObject).ToArray())
        {
            _ = _previousLocalOverrides.Remove(stale);
        }

        if (result.LocalApplied && result.LocalIds.Length > 0)
        {
            _previousLocalOverrides[document] = (result.ViewId, result.LocalIds);
        }
        else
        {
            _ = _previousLocalOverrides.Remove(document);
        }
    }

    private void ResetPreviousLocalOverrides(Document document)
    {
        if (!_previousLocalOverrides.TryGetValue(document, out var previous))
        {
            return;
        }

        if (previous.ViewId.ToElement<View>(document) is { } previousView)
        {
            ViewGraphicsHelper.ResetElementOverrides(previousView, previous.LocalIds);
        }
    }

    private static bool ApplyLinkedElementFilter(Document document, View3D view, Element? linkedElement, ElementId? solidFillId)
    {
        string filterName = ClashLinkFilterName.Build(document.Application.Username);
        if (linkedElement is null)
        {
            RemoveExistingFilter(document, view, filterName);
            return true;
        }

        if (linkedElement.Category is not { } category
            || !ParameterFilterUtilities.GetAllFilterableCategories().Contains(category.Id))
        {
            RemoveExistingFilter(document, view, filterName);
            _logger.LogWarning("Linked clash element {ElementId} category cannot be filtered on view {ViewName}",
                ElementIdHelper.GetRaw(linkedElement.Id), view.Name);
            return false;
        }

        var categoryIds = new HashSet<ElementId> { category.Id };
        List<ElementFilter> rules = BuildLinkedElementRules(document, categoryIds, linkedElement);
        _logger.LogDebug("Linked clash element {ElementId}: {RuleCount} filter rules for view {ViewName}",
            ElementIdHelper.GetRaw(linkedElement.Id), rules.Count, view.Name);
        try
        {
            if (rules.Count == 0)
            {
                RemoveExistingFilter(document, view, filterName);
                _logger.LogWarning("No filterable rules found for linked clash element {ElementId} on view {ViewName}",
                    ElementIdHelper.GetRaw(linkedElement.Id), view.Name);
                return false;
            }

            ParameterFilterElement filter = ViewGraphicsHelper.CreateOrUpdateParameterFilter(document, filterName, categoryIds);
            if (rules.Count == 1)
            {
                filter.SetElementFilter(rules[0]);
            }
            else
            {
                using var combined = new LogicalAndFilter(rules);
                filter.SetElementFilter(combined);
            }

            using var red = new Color(220, 0, 0);
            using OverrideGraphicSettings redOverride = ViewGraphicsHelper.CreateSolidColorOverride(red, solidFillId);
            _ = redOverride.SetSurfaceTransparency(ClashElementTransparency);
            return ViewGraphicsHelper.ApplyFilterOverrides(view, filter.Id, redOverride, _logger);
        }
        finally
        {
            foreach (ElementFilter ruleFilter in rules)
            {
                ruleFilter.Dispose();
            }
        }
    }

    private static void RemoveExistingFilter(Document document, View3D view, string filterName)
    {
        if (ViewGraphicsHelper.FindParameterFilter(document, filterName) is { } existing)
        {
            ViewGraphicsHelper.RemoveFilterIfApplied(view, existing.Id, _logger);
        }
    }

    private static List<ElementFilter> BuildLinkedElementRules(Document document, ISet<ElementId> categoryIds, Element linkedElement)
    {
        var rules = new List<ElementFilter>();
        var addedParameters = new HashSet<ElementId>();
        ICollection<ElementId> filterableIds = ParameterFilterUtilities.GetFilterableParametersInCommon(document, categoryIds);
        var filterableParameters = new HashSet<ElementId>(filterableIds);

        try
        {
            if (linkedElement.GetTypeId().ToElement<ElementType>(linkedElement.Document) is { } elementType)
            {
                if (!string.IsNullOrEmpty(elementType.Name))
                {
                    var typeParamId = new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME);
                    if (addedParameters.Add(typeParamId))
                    {
                        using FilterRule typeRule = ViewGraphicsHelper.CreateStringEqualsRule(typeParamId, elementType.Name);
                        TryAddRule(document, categoryIds, typeRule, rules);
                    }
                }
                if (!string.IsNullOrEmpty(elementType.FamilyName))
                {
                    var familyParamId = new ElementId(BuiltInParameter.ALL_MODEL_FAMILY_NAME);
                    if (addedParameters.Add(familyParamId))
                    {
                        using FilterRule familyRule = ViewGraphicsHelper.CreateStringEqualsRule(familyParamId, elementType.FamilyName);
                        TryAddRule(document, categoryIds, familyRule, rules);
                    }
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
                    if (double.IsNaN(value) || double.IsInfinity(value) || !addedParameters.Add(param.Id))
                    {
                        continue;
                    }

                    double delta = Math.Max(Math.Abs(value / 1000.0), 1e-5);
                    double lowerBound = value - delta;
                    double upperBound = value + delta;
                    using FilterRule lowerRule = ParameterFilterRuleFactory.CreateGreaterOrEqualRule(param.Id, lowerBound, 1e-6);
                    using FilterRule upperRule = ParameterFilterRuleFactory.CreateLessOrEqualRule(param.Id, upperBound, 1e-6);
                    ElementParameterFilter? lowerFilter = null;
                    ElementParameterFilter? upperFilter = null;
                    try
                    {
                        lowerFilter = new ElementParameterFilter(lowerRule);
                        upperFilter = new ElementParameterFilter(upperRule);
                        if (ViewGraphicsHelper.IsFilterRuleValid(document, categoryIds, lowerFilter)
                            && ViewGraphicsHelper.IsFilterRuleValid(document, categoryIds, upperFilter))
                        {
                            rules.Add(lowerFilter);
                            lowerFilter = null;
                            rules.Add(upperFilter);
                            upperFilter = null;
                        }
                    }
                    finally
                    {
                        lowerFilter?.Dispose();
                        upperFilter?.Dispose();
                    }
                }
                else if (param.StorageType == StorageType.Integer)
                {
                    if (!addedParameters.Add(param.Id))
                    {
                        continue;
                    }

                    using FilterRule intRule = ParameterFilterRuleFactory.CreateEqualsRule(param.Id, param.AsInteger());
                    TryAddRule(document, categoryIds, intRule, rules);
                }
                else if (param.StorageType == StorageType.String)
                {
                    string? text = param.AsString();
                    if (string.IsNullOrEmpty(text) || !addedParameters.Add(param.Id))
                    {
                        continue;
                    }

                    using FilterRule strRule = ViewGraphicsHelper.CreateStringEqualsRule(param.Id, text);
                    TryAddRule(document, categoryIds, strRule, rules);
                }
            }

            return rules;
        }
        catch
        {
            foreach (ElementFilter ruleFilter in rules)
            {
                ruleFilter.Dispose();
            }
            throw;
        }
    }

    private static void TryAddRule(Document document, ISet<ElementId> categoryIds, FilterRule rule, List<ElementFilter> rules)
    {
        var candidate = new ElementParameterFilter(rule);
        if (ViewGraphicsHelper.IsFilterRuleValid(document, categoryIds, candidate))
        {
            rules.Add(candidate);
        }
        else
        {
            candidate.Dispose();
        }
    }
}
