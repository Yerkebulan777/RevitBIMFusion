using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Read-only снимок линейных размеров исходного вида. Живые Revit-объекты читаются и освобождаются здесь же;
/// наружу уходят только значения. Источник не изменяется.
/// </summary>
internal static class DimensionCopySourceReader
{
    private const double MinimumLineFt = 1e-6;

    /// <summary>Длина временной модели unbound-линии: нужна только для координат witness.</summary>
    private const double UnboundProbeFt = 1;

    internal static List<CopyChainSource> Read(ViewPlan view, DimensionCopyTolerances tolerances)
    {
        List<CopyChainSource> chains = [];
        foreach (Dimension dimension in ExistingLinearDimensionPolicy.CollectOwnedLinearDimensions(view))
        {
            chains.Add(ReadChain(view.Document, dimension, tolerances));
        }

        return chains;
    }

    internal static CopyChainSource ReadChain(Document doc, Dimension dimension, DimensionCopyTolerances tolerances)
    {
        long dimensionId = ElementIdHelper.GetRaw(dimension.Id);
        long typeId = ElementIdHelper.GetRaw(dimension.DimensionType.Id);
        DimensionCopyStatus status = TryReadGeometry(
            doc,
            dimension,
            tolerances,
            out CopyLinePlan line,
            out List<CopyWitness> witnesses,
            out List<CopyHostAxis> hosts,
            out string detail);
        if (status != DimensionCopyStatus.Ready)
        {
            return Skipped(dimensionId, dimension.UniqueId, typeId, detail);
        }

        IReadOnlyList<double> intervals = DimensionCopyGeometry.Intervals(DimensionCopyGeometry.Along(witnesses));
        ReadMeasured(dimension, out IReadOnlyList<double> reported, out double? whole);
        status = DimensionCopyGeometry.ValidateMeasurements(intervals, reported, whole, tolerances, out detail);
        return status == DimensionCopyStatus.Ready
            ? new CopyChainSource(dimensionId, dimension.UniqueId, typeId, line, witnesses, hosts, intervals, DimensionCopyStatus.Ready, string.Empty)
            : Skipped(dimensionId, dimension.UniqueId, typeId, detail);
    }

    /// <summary>
    /// Геометрия линейного размера. Bound-линия читается по концам; unbound-линия концов не имеет,
    /// поэтому координаты witness читаются от Origin вдоль Direction, а линия восстанавливается по ним
    /// с запасом <see cref="DimensionCopyTolerances.PositionFt"/>. Witness.Along пересчитывается от нового начала.
    /// </summary>
    internal static DimensionCopyStatus TryReadGeometry(
        Document doc,
        Dimension dimension,
        DimensionCopyTolerances tolerances,
        out CopyLinePlan line,
        out List<CopyWitness> witnesses,
        out List<CopyHostAxis> hosts,
        out string detail)
    {
        line = default;
        witnesses = [];
        hosts = [];
        detail = string.Empty;
        if (dimension.Curve is not Line curve)
        {
            detail = "curve is not a line";
            return DimensionCopyStatus.Unsupported;
        }

        CopyLinePlan model;
        if (curve.IsBound)
        {
            if (CopyLinePlan.TryCreate(curve.GetEndPoint(0), curve.GetEndPoint(1), MinimumLineFt) is not { } bound)
            {
                detail = "zero-length line";
                return DimensionCopyStatus.Unsupported;
            }

            model = bound;
        }
        else
        {
            double projection = Math.Sqrt((curve.Direction.X * curve.Direction.X) + (curve.Direction.Y * curve.Direction.Y));
            if (projection < DimensionCopyTolerances.SemanticEpsilon)
            {
                detail = "unbound line has no XY direction";
                return DimensionCopyStatus.Unsupported;
            }

            XYZ unit = new(curve.Direction.X / projection, curve.Direction.Y / projection, 0);
            model = new CopyLinePlan(new XYZ(curve.Origin.X, curve.Origin.Y, 0), unit, UnboundProbeFt);
        }

        DimensionCopyStatus status = TryReadWitnesses(doc, model, dimension.References, out witnesses, out hosts, out detail);
        if (status != DimensionCopyStatus.Ready)
        {
            return status;
        }

        if (curve.IsBound)
        {
            line = model;
            return DimensionCopyStatus.Ready;
        }

        if (DimensionCopyGeometry.BoundUnboundLine(
                curve.Origin,
                curve.Direction,
                DimensionCopyGeometry.Along(witnesses),
                tolerances.PositionFt,
                MinimumLineFt) is not { } bounded)
        {
            detail = "unbound line cannot be bounded";
            return DimensionCopyStatus.Unsupported;
        }

        // Начало сдвинулось на запас: координаты witness пересчитываются от него, порядок сохраняется.
        double shift = (model.Start - bounded.Start).DotProduct(bounded.Direction);
        witnesses = [.. witnesses.Select(witness => witness with { Along = witness.Along + shift })];
        line = bounded;
        return DimensionCopyStatus.Ready;
    }

    /// <summary>
    /// Ссылки размера разворачиваются в геометрию: стена — планарная грань, Grid — пересечение оси с линией.
    /// Ссылки на прочие элементы, непланарные грани и грани не перпендикулярные линии — unsupported-reference.
    /// </summary>
    internal static DimensionCopyStatus TryReadWitnesses(
        Document doc,
        CopyLinePlan line,
        ReferenceArray references,
        out List<CopyWitness> witnesses,
        out List<CopyHostAxis> hosts,
        out string detail)
    {
        witnesses = [];
        hosts = [];
        detail = string.Empty;
        if (references.Size < 2)
        {
            detail = "references " + references.Size;
            return DimensionCopyStatus.Unsupported;
        }

        foreach (Reference reference in references)
        {
            try
            {
                switch (doc.GetElement(reference.ElementId))
                {
                    case Wall wall:
                        if (!TryReadWallWitness(line, wall, reference, out CopyWitness wallWitness, out CopyHostAxis wallAxis, out detail))
                        {
                            return DimensionCopyStatus.Unsupported;
                        }

                        witnesses.Add(wallWitness);
                        AddHost(hosts, wallAxis);
                        break;
                    case Grid grid:
                        if (!TryReadGridWitness(line, grid, out CopyWitness gridWitness, out CopyHostAxis gridAxis, out detail))
                        {
                            return DimensionCopyStatus.Unsupported;
                        }

                        witnesses.Add(gridWitness);
                        AddHost(hosts, gridAxis);
                        break;
                    case null:
                        detail = "reference " + reference.ElementId + " is gone";
                        return DimensionCopyStatus.Unsupported;
                    default:
                        detail = "reference " + reference.ElementId + " is not a wall or grid";
                        return DimensionCopyStatus.Unsupported;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                detail = "reference " + reference.ElementId + ": " + ex.Message;
                return DimensionCopyStatus.Unsupported;
            }
        }

        witnesses = [.. DimensionCopyGeometry.Ordered(witnesses)];
        if (witnesses.Count < 2)
        {
            detail = "witnesses " + witnesses.Count;
            return DimensionCopyStatus.Unsupported;
        }

        return DimensionCopyStatus.Ready;
    }

    private static bool TryReadWallWitness(
        CopyLinePlan line,
        Wall wall,
        Reference reference,
        out CopyWitness witness,
        out CopyHostAxis host,
        out string detail)
    {
        witness = default;
        host = default;
        detail = string.Empty;

        // Тонкие стены не входят в индекс целей (PlanHostSnapshot): без проверки — ложный host-not-found.
        if (BoundaryWeightResolver.IsThinWall(wall))
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": thin";
            return false;
        }

        if (wall.Location is not LocationCurve { Curve: Line location } || !location.IsBound)
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": location is not a straight line";
            return false;
        }

        if (wall.GetGeometryObjectFromReference(reference) is not PlanarFace face)
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": reference is not a planar face";
            return false;
        }

        if (!VectorHelper.IsParallel(face.FaceNormal, line.Direction))
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": face is not perpendicular to the line";
            return false;
        }

        if (CopyHostAxis.TryCreate(
                ElementIdHelper.GetRaw(wall.Id),
                isGrid: false,
                new XYZ(location.GetEndPoint(0).X, location.GetEndPoint(0).Y, 0),
                new XYZ(location.GetEndPoint(1).X, location.GetEndPoint(1).Y, 0),
                WallWidth(wall),
                MinimumLineFt) is not { } wallAxis)
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": zero-length axis";
            return false;
        }

        XYZ center = Center(face);
        host = wallAxis;
        witness = new CopyWitness(
            ElementIdHelper.GetRaw(wall.Id),
            IsGrid: false,
            line.Along(center),
            line.Offset(center));
        return true;
    }

    private static bool TryReadGridWitness(
        CopyLinePlan line,
        Grid grid,
        out CopyWitness witness,
        out CopyHostAxis host,
        out string detail)
    {
        witness = default;
        host = default;
        detail = string.Empty;
        if (grid.Curve is not Line axis || !axis.IsBound)
        {
            detail = "grid " + grid.Id + ": curve is not a bound line";
            return false;
        }

        if (!VectorHelper.IsPerpendicular(axis.Direction, line.Direction))
        {
            detail = "grid " + grid.Id + ": not crossing the dimension line";
            return false;
        }

        if (CopyHostAxis.TryCreate(
                ElementIdHelper.GetRaw(grid.Id),
                isGrid: true,
                new XYZ(axis.GetEndPoint(0).X, axis.GetEndPoint(0).Y, 0),
                new XYZ(axis.GetEndPoint(1).X, axis.GetEndPoint(1).Y, 0),
                thickness: 0,
                MinimumLineFt) is not { } gridAxis)
        {
            detail = "grid " + grid.Id + ": zero-length axis";
            return false;
        }

        if (DimensionCopyGeometry.CrossingAlong(line, gridAxis.Start, gridAxis.Direction, gridAxis.Length) is not double along)
        {
            detail = "grid " + grid.Id + ": no intersection with the line";
            return false;
        }

        host = gridAxis;
        witness = new CopyWitness(ElementIdHelper.GetRaw(grid.Id), IsGrid: true, along, 0);
        return true;
    }

    private static double WallWidth(Wall wall)
    {
        try
        {
            return wall.Width;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return 0;
        }
    }

    private static void AddHost(List<CopyHostAxis> hosts, CopyHostAxis host)
    {
        if (!hosts.Any(existing => existing.HostId == host.HostId))
        {
            hosts.Add(host);
        }
    }

    internal static XYZ Center(PlanarFace face) => PlanarMath.Centroid(PlanLineDimensioner.GetFaceCorners(face));

    /// <summary>Фактические сегменты размера; для двух привязок Revit возвращает единое Value.</summary>
    internal static void ReadMeasured(Dimension dimension, out IReadOnlyList<double> segments, out double? whole)
    {
        var values = new List<double>();
        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (segment.Value is double value && value > 0)
            {
                values.Add(value);
            }
        }

        segments = values;
        whole = null;
        if (values.Count > 0)
        {
            return;
        }

        try
        {
            whole = dimension.Value;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            whole = null;
        }
    }

    private static CopyChainSource Skipped(long dimensionId, string uniqueId, long typeId, string detail)
        => new(dimensionId, uniqueId, typeId, null, [], [], [], DimensionCopyStatus.Unsupported, detail);
}
