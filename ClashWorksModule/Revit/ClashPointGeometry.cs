using Autodesk.Revit.DB;
using ClashWorksModule.Core;

namespace ClashWorksModule.Revit;

/// <summary>Owned by one point search. The zoom and pipe plan borrow its geometry until the request ends.</summary>
internal sealed class ClashPointGeometry(Element host) : IDisposable
{
    private sealed class Entry(LinkedClashElement item) : IDisposable
    {
        public ExtractedElementGeometry Geometry { get; } =
            ClashGeometryExtractor.ExtractElementSolidsAndMeshes(item.Element, item.Transform);

        public ClashGeometryExtractor.IntersectionResult? Result { get; set; }

        public void Dispose()
        {
            Result?.Dispose();
            Geometry.Dispose();
        }
    }

    private readonly Dictionary<(ElementId Link, ElementId Element), Entry> _linked = [];

    public ExtractedElementGeometry Host { get; } = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(host);

    public ExtractedElementGeometry Linked(LinkedClashElement item) => GetEntry(item).Geometry;

    public ClashGeometryExtractor.IntersectionResult Intersection(LinkedClashElement item, Box3D?[]? boxes = null)
    {
        Entry entry = GetEntry(item);
        return entry.Result ??= ClashGeometryExtractor.TryComputeSolidIntersections(Host.Solids, entry.Geometry.Solids, boxes);
    }

    private Entry GetEntry(LinkedClashElement item)
    {
        var key = (item.Instance.Id, item.Element.Id);
        if (!_linked.TryGetValue(key, out var entry))
        {
            _linked[key] = entry = new Entry(item);
        }
        return entry;
    }

    public void Release(LinkedClashElement item)
    {
        var key = (item.Instance.Id, item.Element.Id);
        _linked[key].Dispose();
        _linked.Remove(key);
    }

    public void Dispose()
    {
        foreach (Entry entry in _linked.Values)
        {
            entry.Dispose();
        }
        Host.Dispose();
    }
}
