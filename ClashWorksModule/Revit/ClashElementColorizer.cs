using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashElementColorizer
{
    private const string LegacyLinkFilterPrefix = "RevitBIMFusion - ClashWorks Link";
    private const int SurroundingTransparency = 50;
    // Transparency 0 means "not overridden" and would let the category transparency through; 1% looks opaque.
    private const int ClashElementTransparency = 1;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashElementColorizer));

    public static void Apply(Document document, View3D view, IReadOnlyList<Element> localElements)
    {
        ElementId? solidFillId = ViewGraphicsHelper.FindSolidFillPatternId(document);
        IList<ElementId> previousHighlights = ClashReviewView.GetHighlightedElements(view);
        ViewGraphicsHelper.ResetElementOverrides(view, previousHighlights);
        // Category overrides also reach linked elements shown "By host view"; element overrides and DirectContext3D win over them.
        ViewGraphicsHelper.SetModelCategoryTransparency(view, SurroundingTransparency, _logger);
        RemoveLegacyLinkFilters(document, view);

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

        ClashReviewView.SetHighlightedElements(view, localApplied ? localIds : []);
    }

    private static void RemoveLegacyLinkFilters(Document document, View3D view)
    {
        if (!view.AreGraphicsOverridesAllowed())
        {
            return;
        }

        ICollection<ElementId> filterIds = view.GetFilters();
        foreach (ElementId filterId in filterIds)
        {
            if (filterId.ToElement<ParameterFilterElement>(document) is { } filter
                && filter.Name.StartsWith(LegacyLinkFilterPrefix, StringComparison.OrdinalIgnoreCase))
            {
                ViewGraphicsHelper.RemoveFilterIfApplied(view, filterId, _logger);
            }
        }
    }
}
