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

    public static Element[] FindLocalNeighbours(FocusGeometryInput input, List<Solid> local, List<Solid> linked, long[] resolvedIds)
    {
        if (linked.Count == 0 || input.LocalElements.Count == 0)
        {
            return [];
        }

        try
        {
            Document document = input.OpeningContext.Document;
            double tolerance = UnitManager.MmToFoot(1);
            Box3D box = input.LocalBox.Expand(tolerance);
            using var outline = new Outline(new XYZ(box.MinX, box.MinY, box.MinZ), new XYZ(box.MaxX, box.MaxY, box.MaxZ));
            using var nearby = new BoundingBoxIntersectsFilter(outline);
            var excluded = new HashSet<ElementId>(input.LocalElements.SelectMany(WithInsulation));
            foreach (long raw in resolvedIds)
            {
                if (ElementIdHelper.TryCreate(raw, out ElementId id) && document.GetElement(id) is { } resolved)
                {
                    excluded.UnionWith(WithInsulation(resolved));
                }
            }

            var connected = new HashSet<ElementId>();
            foreach (Element element in input.LocalElements)
            {
                CollectConnections(element is InsulationLiningBase layer ? document.GetElement(layer.HostElementId) : element, connected);
            }

            var result = new Dictionary<ElementId, Element>();
            foreach (Solid obstacle in linked)
            {
                using var intersects = new ElementIntersectsSolidFilter(obstacle);
                using var collector = new FilteredElementCollector(document);
                foreach (Element candidate in collector.WhereElementIsNotElementType().WherePasses(nearby).WherePasses(intersects))
                {
                    if (candidate is RevitLinkInstance || excluded.Contains(candidate.Id) || result.ContainsKey(candidate.Id))
                    {
                        continue;
                    }

                    ElementId host = candidate is InsulationLiningBase insulation ? insulation.HostElementId : candidate.Id;
                    using ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(candidate);
                    if (geometry.Solids.Any(solid => Penetrates(solid, obstacle)) &&
                        (connected.Contains(host) || Touches(geometry.Solids, local, tolerance)))
                    {
                        result.Add(candidate.Id, candidate);
                    }
                }
            }
            return result.Values.ToArray();
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            _logger.LogWarning(ex, "Could not check neighbours for clash {Clash}", input.Clash);
            return [];
        }
    }

    private static void CollectConnections(Element element, HashSet<ElementId> connected)
    {
        ConnectorManager? manager = element switch
        {
            MEPCurve curve => curve.ConnectorManager,
            FamilyInstance family => family.MEPModel?.ConnectorManager,
            _ => null,
        };
        if (manager is null)
        {
            return;
        }

        foreach (Connector connector in manager.Connectors)
        {
            if (connector.ConnectorType != ConnectorType.End || !connector.IsConnected)
            {
                continue;
            }
            foreach (Connector other in connector.AllRefs)
            {
                if (other.ConnectorType != ConnectorType.Logical && connector.IsConnectedTo(other))
                {
                    connected.Add(other.Owner.Id);
                }
            }
        }
    }

    private static bool Penetrates(Solid solid, Solid obstacle)
    {
        try
        {
            using Solid overlap = BooleanOperationsUtils.ExecuteBooleanOperation(solid, obstacle, BooleanOperationsType.Intersect);
            return overlap.Faces.Size > 0 && Math.Abs(overlap.Volume) > 0;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }

    private static bool Touches(List<Solid> candidate, List<Solid> local, double tolerance)
    {
        foreach (Solid current in local)
        {
            foreach (Solid solid in candidate)
            {
                if (Penetrates(solid, current) || EdgesNearFaces(solid, current, tolerance) || EdgesNearFaces(current, solid, tolerance))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool EdgesNearFaces(Solid source, Solid target, double tolerance)
    {
        foreach (Edge edge in source.Edges)
        {
            foreach (XYZ point in edge.Tessellate())
            {
                foreach (Face face in target.Faces)
                {
                    using IntersectionResult? projection = face.Project(point);
                    if (projection?.Distance <= tolerance)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }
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
