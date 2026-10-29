using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Индекс целевого вида: видимые стены и оси с прямой XY-геометрией. Кэш живёт один целевой вид
/// и освобождается вместе с геометрией; ссылки на исходный вид сюда не попадают.
/// </summary>
internal sealed class DimensionCopyTargetIndex : IDisposable
{
    private const double MinimumLengthFt = 1e-6;

    private const double HostCellFt = 10;

    private readonly PlanHostSnapshot _hosts;
    private readonly PlanLineDimensioner.GeometryCache _cache;
    private readonly Dictionary<long, Wall> _walls = [];
    private readonly Dictionary<long, Grid> _grids = [];
    private readonly List<CopyHostAxis> _wallAxes = [];
    private readonly List<CopyHostAxis> _gridAxes = [];
    private readonly List<CopyHostAxis> _axes = [];
    private readonly PlanXyIndex _index = new(HostCellFt);
    private readonly ViewPlan _view;

    private DimensionCopyTargetIndex(ViewPlan view, double cutZ, PlanHostSnapshot hosts)
    {
        _view = view;
        CutZ = cutZ;
        _hosts = hosts;
        _cache = new PlanLineDimensioner.GeometryCache(cutZ);
        Collect();
    }

    internal double CutZ { get; }

    internal IReadOnlyList<CopyHostAxis> WallAxes => _wallAxes;

    internal IReadOnlyList<CopyHostAxis> GridAxes => _gridAxes;

    internal static DimensionCopyTargetIndex Create(ViewPlan view, double cutZ)
    {
        PlanHostSnapshot hosts = PlanHostSnapshot.CaptureVisibleHosts(view, cutZ);
        try
        {
            return new DimensionCopyTargetIndex(view, cutZ, hosts);
        }
        catch (Exception)
        {
            hosts.Dispose();
            throw;
        }
    }

    internal Line CreateLine(CopyLinePlan line) => Line.CreateBound(
        new XYZ(line.Start.X, line.Start.Y, CutZ),
        new XYZ(line.End.X, line.End.Y, CutZ));

    /// <summary>Кандидаты граней целевой стены через существующий механизм AutoDIM (CutZ, clip, Z-контроль).</summary>
    internal List<PlanLineDimensioner.FaceCandidate> CollectWallCandidates(CopyLinePlan line, long wallId, out string? miss)
    {
        miss = null;
        if (!_walls.ContainsKey(wallId))
        {
            return [];
        }

        var misses = new Dictionary<long, string>();
        using Line dimensionLine = CreateLine(line);
        List<PlanLineDimensioner.FaceCandidate> candidates = PlanLineDimensioner.CollectCandidates(
            _view,
            dimensionLine,
            [wallId],
            _cache,
            misses);
        miss = misses.TryGetValue(wallId, out string? reason) ? reason : null;
        return candidates;
    }

    internal Reference? GetGridReference(long gridId)
        => _grids.TryGetValue(gridId, out Grid? grid) ? _cache.GetGridReference(grid, _view) : null;

    internal string StableKey(Reference reference) => _cache.GetStableReferenceKey(reference, _view.Document);

    public void Dispose()
    {
        _cache.Dispose();
        _hosts.Dispose();
    }

    private void Collect()
    {
        Document doc = _view.Document;
        foreach (PlanHostSnapshot.Host host in _hosts.Hosts)
        {
            if (!host.IsWall
                || host.LocationCurve is not Line location
                || doc.GetElement(host.Id) is not Wall wall
                || TryCreateAxis(wall, location, isGrid: false) is not CopyHostAxis wallAxis)
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(wall.Id);
            _walls[id] = wall;
            _wallAxes.Add(wallAxis);
            AddAxis(wallAxis);
        }

        foreach (Element element in ViewHelper.CollectInView(_view, [BuiltInCategory.OST_Grids]))
        {
            if (element is not Grid grid
                || grid.IsHidden(_view)
                || grid.Curve is not Line axisLine
                || TryCreateAxis(grid, axisLine, isGrid: true) is not CopyHostAxis gridAxis)
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(grid.Id);
            _grids[id] = grid;
            _gridAxes.Add(gridAxis);
            AddAxis(gridAxis);
        }
    }

    private void AddAxis(CopyHostAxis axis)
    {
        _index.Add(_axes.Count, XyBox.FromCorners(axis.Start.X, axis.Start.Y, axis.End.X, axis.End.Y));
        _axes.Add(axis);
    }

    /// <summary>Кандидаты в окрестности исходных осей: масштаб с числом стен, а не полный перебор.</summary>
    internal IReadOnlyList<CopyHostAxis> Nearby(IReadOnlyList<CopyHostAxis> sources, double pad)
    {
        var found = new List<CopyHostAxis>();
        var seen = new HashSet<long>();
        foreach (CopyHostAxis source in sources)
        {
            XyBox box = XyBox.FromCorners(source.Start.X, source.Start.Y, source.End.X, source.End.Y, pad);
            _index.Visit(box, position =>
            {
                CopyHostAxis axis = _axes[position];
                if (seen.Add(axis.HostId))
                {
                    found.Add(axis);
                }
            });
        }

        return found;
    }

    private static CopyHostAxis? TryCreateAxis(Element element, Line line, bool isGrid)
    {
        if (!line.IsBound)
        {
            return null;
        }

        double thickness = 0;
        if (!isGrid)
        {
            try
            {
                thickness = ((Wall)element).Width;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                return null;
            }
        }

        return CopyHostAxis.TryCreate(
            ElementIdHelper.GetRaw(element.Id),
            isGrid,
            new XYZ(line.GetEndPoint(0).X, line.GetEndPoint(0).Y, 0),
            new XYZ(line.GetEndPoint(1).X, line.GetEndPoint(1).Y, 0),
            thickness,
            MinimumLengthFt);
    }
}
