using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashElementColorizer
{
    private const int SurroundingTransparency = 50;
    // Transparency 0 means "not overridden" and would let the category transparency through; 1% looks opaque.
    private const int ClashElementTransparency = 1;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashElementColorizer));

    public static void Apply(Document document, View3D view, IReadOnlyList<Element> localElements, Element? secondLocal)
    {
        ElementId? solidFillId = ViewGraphicsHelper.FindSolidFillPatternId(document);
        IList<ElementId> previousHighlights = ClashReviewView.GetHighlightedElements(view);
        ViewGraphicsHelper.ResetElementOverrides(view, previousHighlights);
        // Category overrides also reach linked elements shown "By host view"; element overrides and DirectContext3D win over them.
        ViewGraphicsHelper.SetModelCategoryTransparency(view, SurroundingTransparency, _logger);

        ElementId[] localIds = [];
        bool localApplied = false;
        if (localElements.Count > 0)
        {
            // Host and insulation ids come from the model, not the report: an invalid or unloaded one would fail the whole transaction.
            localIds = localElements.SelectMany(WithInsulation).Distinct()
                .Where(id => id != ElementId.InvalidElementId && id.ToElementOrDefault(document) is not null)
                .ToArray();
            using var red = new Color(220, 0, 0);
            using OverrideGraphicSettings redOverride = ViewGraphicsHelper.CreateSolidColorOverride(red, solidFillId);
            _ = redOverride.SetSurfaceTransparency(ClashElementTransparency);
            localApplied = ViewGraphicsHelper.ApplyElementOverrides(view, localIds, redOverride);
            if (localApplied && secondLocal is not null)
            {
                // A host and its insulation can themselves be the two sides of the clash.
                IEnumerable<ElementId> greenIds = WithInsulation(secondLocal).Intersect(localIds)
                    .Where(id => id != localElements[0].Id);
                using var green = new Color(0, 180, 0);
                using OverrideGraphicSettings greenOverride = ViewGraphicsHelper.CreateSolidColorOverride(green, solidFillId);
                _ = greenOverride.SetSurfaceTransparency(ClashElementTransparency);
                _ = ViewGraphicsHelper.ApplyElementOverrides(view, greenIds, greenOverride);
            }
        }

        ClashReviewView.SetHighlightedElements(view, localApplied ? localIds : []);
    }

    // A pipe and its insulation are separate elements and the report names only one of them; paint both or the other stays plain.
    // shortcut: duct lining (DuctLining) is not followed, add it when lined ducts show the same gap.
    internal static IEnumerable<ElementId> WithInsulation(Element element)
    {
        yield return element.Id;
        Element? host = element;
        if (element is InsulationLiningBase layer)
        {
            if (layer.HostElementId == ElementId.InvalidElementId)
            {
                yield break;
            }

            yield return layer.HostElementId;
            host = layer.HostElementId.ToElementOrDefault(element.Document);
        }

        foreach (ElementId insulationId in GetInsulationIds(host))
        {
            yield return insulationId;
        }
    }

    internal static ICollection<ElementId> GetInsulationIds(Element? host)
    {
        if (host is null)
        {
            return Array.Empty<ElementId>();
        }

        try
        {
            return InsulationLiningBase.GetInsulationIds(host.Document, host.Id);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            return Array.Empty<ElementId>();
        }
    }
}
