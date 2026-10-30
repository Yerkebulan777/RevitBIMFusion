using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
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

    /// <summary>
    /// Запас бокса стены сверх толщины: грани стыков выходят за концы Location Line
    /// на толщину примыкающей стены. Только предотбор — решает геометрия граней.
    /// </summary>
    private const double WallFacePadFt = 3;

    /// <summary>Грань стены цели: ссылка для размера и её положение в координатах линии.</summary>
    internal readonly record struct WallFace(Reference Reference, CopyFacePlan Plan);

    private readonly PlanHostSnapshot _hosts;
    private readonly PlanLineDimensioner.GeometryCache _cache;
    private readonly Dictionary<long, Wall> _walls = [];
    private readonly Dictionary<long, Grid> _grids = [];
    private readonly List<CopyHostAxis> _wallAxes = [];
    private readonly List<CopyHostAxis> _gridAxes = [];
    private readonly List<CopyHostAxis> _axes = [];
    private readonly PlanXyIndex _index = new(HostCellFt);
    private readonly PlanXyIndex _wallIndex = new(HostCellFt);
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
        PlanHostSnapshot hosts = PlanHostSnapshot.CaptureVisibleHosts(view, cutZ, includeThinWalls: true);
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

    /// <summary>
    /// Грани стен цели, параллельные исходной грани и пересекающие Cut Plane, в окрестности центра
    /// исходной грани. Стена не сопоставляется с исходной: на этажах у неё другой Id, длина, тип и Location Line.
    /// </summary>
    internal List<WallFace> CollectWallFaces(CopyLinePlan line, CopyWitness witness, DimensionCopyTolerances tolerances, out int outsideCut)
    {
        outsideCut = 0;
        XYZ center = DimensionCopyGeometry.FaceCenter(line, witness);
        XYZ across = line.Normal * (witness.HalfSpan + tolerances.PositionFt);
        XYZ along = line.Direction * tolerances.PositionFt;
        XYZ low = center - across - along;
        XYZ high = center + across + along;
        XYZ lowHigh = center - across + along;
        XYZ highLow = center + across - along;
        XyBox box = new(
            Math.Min(Math.Min(low.X, high.X), Math.Min(lowHigh.X, highLow.X)),
            Math.Min(Math.Min(low.Y, high.Y), Math.Min(lowHigh.Y, highLow.Y)),
            Math.Max(Math.Max(low.X, high.X), Math.Max(lowHigh.X, highLow.X)),
            Math.Max(Math.Max(low.Y, high.Y), Math.Max(lowHigh.Y, highLow.Y)));

        var walls = new List<Wall>();
        _wallIndex.Visit(box, position =>
        {
            if (_walls.TryGetValue(_wallAxes[position].HostId, out Wall? hit))
            {
                walls.Add(hit);
            }
        });

        var faces = new List<WallFace>();
        foreach (Wall wall in walls)
        {
            foreach (PlanLineDimensioner.CachedFace face in _cache.GetWallSideFaces(wall).Concat(_cache.GetWallSolidFaces(wall)))
            {
                // Только вертикальная грань, перпендикулярная линии и рассечённая Cut Plane:
                // верх/низ стены CrossZ не отличает, их отсекает Z-нормаль.
                if (Math.Abs(face.Normal.Z) > tolerances.AngleSin
                    || Math.Abs(DimensionCopyGeometry.Cross(face.Normal, line.Direction)) > tolerances.AngleSin)
                {
                    continue;
                }

                if (face.ZMin > CutZ + DimensionCopyTolerances.SemanticEpsilon
                    || face.ZMax < CutZ - DimensionCopyTolerances.SemanticEpsilon)
                {
                    outsideCut++;
                    continue;
                }

                double offsetMin = double.MaxValue, offsetMax = double.MinValue;
                foreach (XYZ corner in face.Corners)
                {
                    double offset = line.Offset(corner);
                    offsetMin = Math.Min(offsetMin, offset);
                    offsetMax = Math.Max(offsetMax, offset);
                }

                // HostId — элемент ссылки (у составной стены — её часть): так же читает созданный размер.
                faces.Add(new WallFace(
                    face.Reference,
                    new CopyFacePlan(ElementIdHelper.GetRaw(face.Reference.ElementId), line.Along(face.Center), offsetMin, offsetMax)));
            }
        }

        return faces;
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
            _wallIndex.Add(
                _wallAxes.Count,
                XyBox.FromCorners(
                    wallAxis.Start.X,
                    wallAxis.Start.Y,
                    wallAxis.End.X,
                    wallAxis.End.Y,
                    wallAxis.Thickness + WallFacePadFt));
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
