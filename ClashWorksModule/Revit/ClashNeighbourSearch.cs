using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashNeighbourSearch
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashNeighbourSearch));
    private static readonly double ContactTolerance = UnitManager.MmToFoot(PipeContact.NeighbourToleranceMm);

    public static Element[] FindLocalNeighbours(FocusGeometryInput input, List<Solid> local, List<Solid> linked, long[] resolvedIds)
    {
        if (linked.Count == 0 || input.LocalElements.Count == 0 || input.LocalBox is not { } localBox)
        {
            return [];
        }

        using var walk = new NeighbourWalk(input, linked, resolvedIds);
        try
        {
            walk.Run(local, localBox);
        }
        catch (Exception ex) when (IsGeometryError(ex))
        {
            _logger.LogWarning(ex, "Could not check neighbours for clash {Clash}", input.Clash);
        }
        return walk.Neighbours;
    }

    // The outline only narrows the search, the distance decides; padded, it is a box even at a reach of zero.
    private const double OutlinePaddingFeet = 0.01;

    // Model elements of the document whose bounds come within reach of the point; the point and the bounds are in the document's coordinates.
    internal static IEnumerable<(Element Element, Box3D Bounds)> ModelElementsNear(Document document, Box3D point, double reach)
    {
        var center = new XYZ(point.MinX, point.MinY, point.MinZ);
        var extent = new XYZ(reach + OutlinePaddingFeet, reach + OutlinePaddingFeet, reach + OutlinePaddingFeet);
        using var outline = new Outline(center - extent, center + extent);
        using var atPoint = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(document);
        foreach (Element element in collector.WhereElementIsNotElementType().WherePasses(atPoint))
        {
            if (element.Category?.CategoryType != CategoryType.Model
                || element is RevitLinkInstance or SpatialElement
                || ClashGeometryExtractor.TryGetHostBox(element) is not { } box)
            {
                continue;
            }
            if (point.SquaredDistanceTo(box) <= reach * reach)
            {
                yield return (element, box);
            }
        }
    }

    private static bool IsGeometryError(Exception ex) =>
        ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException;

    // The chain walk from the local elements: the growing result doubles as a queue, and only accepted neighbours extend the chain.
    private sealed class NeighbourWalk(FocusGeometryInput input, List<Solid> linked, long[] resolvedIds) : IDisposable
    {
        private readonly Document _document = input.OpeningContext.Document;
        private readonly HashSet<ElementId> _visited = [.. input.LocalElements.SelectMany(ClashElementColorizer.WithInsulation)];
        private readonly HashSet<long> _resolved = [.. resolvedIds];
        private readonly Dictionary<ElementId, ExtractedElementGeometry> _intersections = [];
        private readonly List<ElementIntersectsSolidFilter> _filters = [];
        private readonly List<Element> _result = [];

        public Element[] Neighbours => [.. _result];

        public void Run(List<Solid> local, Box3D localBox)
        {
            foreach (Solid obstacle in linked)
            {
                _filters.Add(new ElementIntersectsSolidFilter(obstacle));
            }

            Expand(input.LocalElements, localBox, local);
            for (int i = 0; i < _result.Count; i++)
            {
                TryExpandFrom(_result[i]);
            }
        }

        public void Dispose()
        {
            foreach (ExtractedElementGeometry geometry in _intersections.Values)
            {
                geometry.Dispose();
            }
            foreach (ElementIntersectsSolidFilter filter in _filters)
            {
                filter.Dispose();
            }
        }

        private void TryExpandFrom(Element neighbour)
        {
            try
            {
                using ExtractedElementGeometry geometry = _intersections[neighbour.Id];
                _intersections.Remove(neighbour.Id);
                Expand([neighbour], ClashGeometryExtractor.TryGetHostBox(neighbour), geometry.Solids);
            }
            catch (Exception ex) when (IsGeometryError(ex))
            {
                _logger.LogWarning(ex, "Clash {Clash}: could not expand neighbour {Id}", input.Clash, ElementIdHelper.GetRaw(neighbour.Id));
            }
        }

        private void Expand(IReadOnlyList<Element> parents, Box3D? bounds, List<Solid> parentSolids)
        {
            var connected = new HashSet<ElementId>();
            HashSet<ElementId> ids = CandidateIds(input, parents, bounds, connected);
            ids.ExceptWith(_visited);
            foreach (ElementId id in ids)
            {
                TryAccept(id, parents, parentSolids, connected);
            }
        }

        private void TryAccept(ElementId id, IReadOnlyList<Element> parents, List<Solid> parentSolids, HashSet<ElementId> connected)
        {
            try
            {
                // A link test is independent of the parent. Only failed contact needs a retry.
                _visited.Add(id);
                Element candidate = _document.GetElement(id);
                if (candidate is null or RevitLinkInstance || _resolved.Contains(ElementIdHelper.GetRaw(id)))
                {
                    return;
                }

                if (LinkedGeometry(id, candidate) is not { } geometry)
                {
                    return;
                }

                ElementId hostId = candidate is InsulationLiningBase insulation ? insulation.HostElementId : id;
                if (connected.Contains(hostId) || PipesTouch(candidate, parents) || Touches(geometry.Solids, parentSolids, ContactTolerance))
                {
                    _result.Add(candidate);
                }
                else
                {
                    _visited.Remove(id);
                }
            }
            catch (Exception ex) when (IsGeometryError(ex))
            {
                _logger.LogWarning(ex, "Clash {Clash}: skipped neighbour {Id}", input.Clash, ElementIdHelper.GetRaw(id));
            }
        }

        // The candidate's geometry when it penetrates the linked element, null otherwise. Kept per element until it is expanded or disposed.
        private ExtractedElementGeometry? LinkedGeometry(ElementId id, Element candidate)
        {
            if (_intersections.TryGetValue(id, out ExtractedElementGeometry? cached))
            {
                return cached;
            }

            int first = _filters.FindIndex(filter => filter.PassesFilter(candidate));
            if (first < 0)
            {
                return null;
            }

            if (_resolved.Count > 0 && ClashElementColorizer.WithInsulation(candidate).Any(part => _resolved.Contains(ElementIdHelper.GetRaw(part))))
            {
                return null;
            }

            ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(candidate);
            _intersections.Add(id, geometry);
            if (IntersectsLink(geometry.Solids, candidate, first))
            {
                return geometry;
            }

            _intersections.Remove(id);
            geometry.Dispose();
            return null;
        }

        private bool IntersectsLink(List<Solid> solids, Element candidate, int first)
        {
            foreach (Solid solid in solids)
            {
                for (int i = first; i < linked.Count; i++)
                {
                    if (Apart(solid, linked[i], 0))
                    {
                        continue;
                    }

                    bool? penetrates = Penetrates(solid, linked[i]);
                    // Revit's own filter decides when the boolean fails: a missed neighbour is worse than one that only touches the link.
                    if (penetrates is null && _filters[i].PassesFilter(candidate))
                    {
                        _logger.LogWarning("Clash {Clash}: solid intersection failed for neighbour {Id}, accepted by the intersection filter",
                            input.Clash, ElementIdHelper.GetRaw(candidate.Id));
                        return true;
                    }
                    if (penetrates == true)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private static HashSet<ElementId> CandidateIds(FocusGeometryInput input, IReadOnlyList<Element> elements, Box3D? bounds, HashSet<ElementId> connected)
    {
        Document document = input.OpeningContext.Document;
        foreach (Element element in elements)
        {
            try
            {
                Element host = element is InsulationLiningBase layer ? document.GetElement(layer.HostElementId) : element;
                CollectConnections(host, connected);
            }
            catch (Exception ex) when (IsGeometryError(ex))
            {
                _logger.LogWarning(ex, "Clash {Clash}: could not read connectors, checking geometry", input.Clash);
            }
        }

        if (bounds is null)
        {
            return connected;
        }
        Box3D box = bounds.Value.Expand(ContactTolerance);
        using var outline = new Outline(new XYZ(box.MinX, box.MinY, box.MinZ), new XYZ(box.MaxX, box.MaxY, box.MaxZ));
        using var nearby = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(document);
        var ids = new HashSet<ElementId>(collector.WhereElementIsNotElementType().WherePasses(nearby).ToElementIds());
        ids.UnionWith(connected);
        return ids;
    }

    // A side contact between crossed pipes can be far from every tessellated end edge.
    private static bool PipesTouch(Element candidate, IReadOnlyList<Element> local)
    {
        if (candidate is not Pipe { Location: LocationCurve { Curve: Line axis } } pipe ||
            pipe.FindParameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() is not double diameter)
        {
            return false;
        }

        foreach (Element element in local)
        {
            if (element is Pipe { Location: LocationCurve { Curve: Line other } } current &&
                current.FindParameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() is double otherDiameter)
            {
                XYZ delta = other.GetEndPoint(0) - axis.GetEndPoint(0);
                XYZ directionA = axis.Direction;
                XYZ directionB = other.Direction;
                double cosine = directionA.DotProduct(directionB);
                double alongA = delta.DotProduct(directionA);
                double alongB = delta.DotProduct(directionB);
                double separationSquared = delta.DotProduct(delta);
                double radii = (diameter + otherDiameter) / 2;
                var axes = new PipeContact.Axes(axis.Length, other.Length, cosine, alongA, alongB, separationSquared);
                if (PipeContact.SidesTouch(axes, radii, ContactTolerance))
                {
                    return true;
                }
            }
        }
        return false;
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

    // Null when Revit cannot compute the intersection, which is not the same as no intersection.
    private static bool? Penetrates(Solid solid, Solid obstacle)
    {
        using var result = ClashGeometryExtractor.TryComputeSolidIntersections([solid], [obstacle]);
        return result.Intersects;
    }

    // Solids whose boxes are farther apart than the tolerance can neither overlap nor touch: skip the costly exact tests.
    private static bool Apart(Solid first, Solid second, double tolerance) =>
        ClashGeometryBounds.FromSolid(first) is { } a && ClashGeometryBounds.FromSolid(second) is { } b
        && !a.Intersects(b, tolerance);

    private static bool Touches(List<Solid> candidate, List<Solid> local, double tolerance)
    {
        foreach (Solid current in local)
        {
            foreach (Solid solid in candidate)
            {
                if (Apart(solid, current, tolerance))
                {
                    continue;
                }
                if (Penetrates(solid, current) == true || EdgesNearFaces(solid, current, tolerance) || EdgesNearFaces(current, solid, tolerance))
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
}
