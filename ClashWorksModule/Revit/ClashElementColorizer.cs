using Autodesk.Revit.DB;
using ClashWorksModule.Core;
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

    public static void Apply(Document document, View3D view, IReadOnlyList<Element> localElements)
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
        }

        ClashReviewView.SetHighlightedElements(view, localApplied ? localIds : []);
    }

    /// <summary>The neighbours that are instances in this model; the report's linked or missing ones are skipped. Painted only.</summary>
    public static Element[] FindLocalNeighbours(Document document, IEnumerable<ClashElement> neighbours, (string ModelName, string ModelPath, string? CentralPath) project) =>
        neighbours
            .Where(item => item.MatchesProject(project.ModelName, project.ModelPath, project.CentralPath))
            .Select(item => ElementIdHelper.TryCreate(item.Id, out ElementId id) ? id.ToElementOrDefault(document) : null)
            .OfType<Element>()
            .Where(element => element is not (RevitLinkInstance or ElementType))
            .ToArray();

    // A pipe and its insulation are separate elements and the report names only one of them; paint both or the other stays plain.
    // shortcut: duct lining (DuctLining) is not followed, add it when lined ducts show the same gap.
    private static IEnumerable<ElementId> WithInsulation(Element element)
    {
        ElementId hostId = element is InsulationLiningBase layer ? layer.HostElementId : element.Id;
        yield return element.Id;
        yield return hostId;
        foreach (ElementId insulationId in InsulationLiningBase.GetInsulationIds(element.Document, hostId))
        {
            yield return insulationId;
        }
    }
}
