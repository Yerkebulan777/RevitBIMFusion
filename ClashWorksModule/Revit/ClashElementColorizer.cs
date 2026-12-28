using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

// The elements themselves are disposed after zooming. Keep only their IDs for later display changes.
internal sealed record ClashElementColors(HashSet<ElementId> Red, HashSet<ElementId> Green);

internal static class ClashElementColorizer
{
    private const int SurroundingTransparency = 50;
    // Transparency 0 means "not overridden" and would let the category transparency through; 1% looks opaque.
    private const int ClashElementTransparency = 1;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashElementColorizer));

    public static ClashElementColors Collect(IReadOnlyList<Element> localElements, Element? secondLocal)
    {
        ElementId? secondId = secondLocal?.Id;
        HashSet<ElementId> redIds = [];
        HashSet<ElementId> greenIds = [];
        foreach (Element element in localElements)
        {
            HashSet<ElementId> ids = secondId is not null && element.Id == secondId ? greenIds : redIds;
            ids.UnionWith(WithInsulation(element));
        }

        if (secondLocal is not null)
        {
            // A host and its insulation can themselves be the two sides of the clash.
            greenIds.Remove(localElements[0].Id);
            redIds.ExceptWith(greenIds);
        }

        return new ClashElementColors(redIds, greenIds);
    }

    private static void ResetPrevious(View3D view)
    {
        ViewGraphicsHelper.ResetElementOverrides(view, ClashReviewView.GetHighlightedElements(view));
    }

    public static void Clear(View3D view)
    {
        ResetPrevious(view);
        ClashReviewView.SetHighlightedElements(view, []);
    }

    public static void BeginFocus(View3D view, ClashElementColors elements, bool highlight)
    {
        ResetPrevious(view);
        // Category overrides also reach linked elements shown "By host view"; element overrides and DirectContext3D win over them.
        ViewGraphicsHelper.SetModelCategoryTransparency(view, SurroundingTransparency, _logger);
        Apply(view, elements, highlight);
    }

    public static void Apply(View3D view, ClashElementColors elements, bool highlight)
    {
        Document document = view.Document;
        ElementId? solidFillId = highlight ? ViewGraphicsHelper.FindSolidFillPatternId(document) : null;
        List<ElementId> highlighted = [];
        ApplyColor(elements.Red, (220, 0, 0));
        ApplyColor(elements.Green, (0, 180, 0));
        ClashReviewView.SetHighlightedElements(view, highlighted);

        void ApplyColor(HashSet<ElementId> ids, (byte R, byte G, byte B) rgb)
        {
            // A stale host or insulation id would fail the whole transaction.
            ids.RemoveWhere(id => id == ElementId.InvalidElementId || id.ToElementOrDefault(document) is null);
            if (ids.Count == 0)
            {
                return;
            }

            using var color = highlight ? new Color(rgb.R, rgb.G, rgb.B) : null;
            using OverrideGraphicSettings overrides = color is not null
                ? ViewGraphicsHelper.CreateSolidColorOverride(color, solidFillId)
                : new OverrideGraphicSettings();
            _ = overrides.SetSurfaceTransparency(ClashElementTransparency);
            if (ViewGraphicsHelper.ApplyElementOverrides(view, ids, overrides))
            {
                highlighted.AddRange(ids);
            }
        }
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
