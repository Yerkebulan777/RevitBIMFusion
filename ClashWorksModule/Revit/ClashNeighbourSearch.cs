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
        if (linked.Count == 0 || input.LocalElements.Count == 0)
        {
            return [];
        }

        Document document = input.OpeningContext.Document;
        var visited = new HashSet<ElementId>(input.LocalElements.SelectMany(ClashElementColorizer.WithInsulation));
        var intersections = new Dictionary<ElementId, ExtractedElementGeometry>();
        var result = new List<Element>();
        var filters = new List<ElementIntersectsSolidFilter>();
        try
        {
            var resolved = new HashSet<long>(resolvedIds);
            foreach (Solid obstacle in linked)
            {
                filters.Add(new ElementIntersectsSolidFilter(obstacle));
            }
            Expand(input.LocalElements, input.LocalBox, local);
            // The growing result doubles as a queue. Only accepted neighbours can extend the chain.
            for (int i = 0; i < result.Count; i++)
            {
                Element current = result[i];
                try
                {
                    using ExtractedElementGeometry geometry = intersections[current.Id];
                    intersections.Remove(current.Id);
                    Expand([current], ClashGeometryExtractor.TryGetHostBox(current), geometry.Solids);
                }
                catch (Exception ex) when (IsGeometryError(ex))
                {
                    _logger.LogWarning(ex, "Clash {Clash}: could not expand neighbour {Id}", input.Clash, ElementIdHelper.GetRaw(current.Id));
                }
            }

            void Expand(IReadOnlyList<Element> elements, Box3D? bounds, List<Solid> solids)
            {
                var connected = new HashSet<ElementId>();
                HashSet<ElementId> ids = CandidateIds(input, elements, bounds, connected);
                ids.ExceptWith(visited);
                foreach (ElementId id in ids)
                {
                    try
                    {
                        // A link test is independent of the parent. Only failed contact needs a retry.
                        visited.Add(id);
                        Element candidate = document.GetElement(id);
                        if (candidate is null or RevitLinkInstance || resolved.Contains(ElementIdHelper.GetRaw(id)))
                        {
                            continue;
                        }

                        if (!intersections.TryGetValue(id, out ExtractedElementGeometry? geometry))
                        {
                            int first = filters.FindIndex(filter => filter.PassesFilter(candidate));
                            if (first < 0)
                            {
                                continue;
                            }

                            if (resolved.Count > 0 && ClashElementColorizer.WithInsulation(candidate).Any(part => resolved.Contains(ElementIdHelper.GetRaw(part))))
                            {
                                continue;
                            }

                            geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(candidate);
                            intersections.Add(id, geometry);
                            if (!IntersectsLink(geometry.Solids, linked, first))
                            {
                                intersections.Remove(id);
                                geometry.Dispose();
                                continue;
                            }
                        }

                        ElementId hostId = candidate is InsulationLiningBase insulation ? insulation.HostElementId : id;
                        if (connected.Contains(hostId) || PipesTouch(candidate, elements) || Touches(geometry.Solids, solids, ContactTolerance))
                        {
                            result.Add(candidate);
                        }
                        else
                        {
                            visited.Remove(id);
                        }
                    }
                    catch (Exception ex) when (IsGeometryError(ex))
                    {
                        _logger.LogWarning(ex, "Clash {Clash}: skipped neighbour {Id}", input.Clash, ElementIdHelper.GetRaw(id));
                    }
                }
            }
        }
        catch (Exception ex) when (IsGeometryError(ex))
        {
            _logger.LogWarning(ex, "Could not check neighbours for clash {Clash}", input.Clash);
        }
        finally
        {
            foreach (ExtractedElementGeometry geometry in intersections.Values)
            {
                geometry.Dispose();
            }
            foreach (ElementIntersectsSolidFilter filter in filters)
            {
                filter.Dispose();
            }
        }
        return result.ToArray();
    }

    private static bool IsGeometryError(Exception ex) =>
        ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException;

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

    private static bool IntersectsLink(List<Solid> solids, List<Solid> linked, int first)
    {
        foreach (Solid solid in solids)
        {
            for (int i = first; i < linked.Count; i++)
            {
                if (Penetrates(solid, linked[i]))
                {
                    return true;
                }
            }
        }
        return false;
    }

    // A side contact between crossed pipes can be far from every tessellated end edge.
    private static bool PipesTouch(Element candidate, IReadOnlyList<Element> local)
    {
        if (candidate is not Pipe { Location: LocationCurve { Curve: Line axis } } pipe ||
            pipe.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() is not double diameter)
        {
            return false;
        }

        foreach (Element element in local)
        {
            if (element is Pipe { Location: LocationCurve { Curve: Line other } } current &&
                current.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() is double otherDiameter)
            {
                XYZ delta = other.GetEndPoint(0) - axis.GetEndPoint(0);
                XYZ u = axis.Direction;
                XYZ v = other.Direction;
                double radii = (diameter + otherDiameter) / 2;
                if (PipeContact.SidesTouch(axis.Length, other.Length, u.DotProduct(v), delta.DotProduct(u),
                    delta.DotProduct(v), delta.DotProduct(delta), radii, ContactTolerance))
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
}
