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
            // Сбой чтения одного размера пропускает только его.
            try
            {
                chains.Add(ReadChain(view.Document, dimension, tolerances));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                chains.Add(Skipped(
                    ElementIdHelper.GetRaw(dimension.Id),
                    dimension.UniqueId,
                    ElementIdHelper.GetRaw(dimension.DimensionType.Id),
                    "read failed: " + ex.Message,
                    null));
            }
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
            out string detail,
            substitution: new WallSubstitution(tolerances.PositionFt));
        if (status != DimensionCopyStatus.Ready)
        {
            return Skipped(dimensionId, dimension.UniqueId, typeId, detail, ReadPlainLine(dimension));
        }

        IReadOnlyList<double> intervals = DimensionCopyGeometry.Intervals(DimensionCopyGeometry.Along(witnesses));
        return new CopyChainSource(
            dimensionId,
            dimension.UniqueId,
            typeId,
            line,
            witnesses,
            hosts,
            intervals,
            DimensionCopyStatus.Ready,
            string.Empty,
            ReadText(dimension, line, witnesses, tolerances));
    }

    /// <summary>
    /// Раскладка текста: по сегменту (у единичного размера — сам размер) смещения текста и выноски
    /// от середины сегмента на линии (по привязкам) и надписи. Нечитаемое свойство даёт null/пустую строку, а не отказ всей цепочки.
    /// </summary>
    internal static CopyTextLayout? ReadText(Dimension dimension, CopyLinePlan line, IReadOnlyList<CopyWitness> witnesses, DimensionCopyTolerances tolerances)
    {
        try
        {
            double[] alongs = [.. witnesses.Select(static witness => witness.Along).OrderBy(static along => along)];
            var segments = new List<CopySegmentText>();
            if (dimension.NumberOfSegments > 1)
            {
                DimensionSegment[] sourceSegments = [.. dimension.Segments.Cast<DimensionSegment>()];
                double[] origins = [.. sourceSegments.Select(segment => line.Along(segment.Origin))];
                int[] intervals = DimensionCopyGeometry.TextIntervals(alongs, origins);
                if (intervals.Length != sourceSegments.Length)
                {
                    return null;
                }

                for (int index = 0; index < sourceSegments.Length; index++)
                {
                    DimensionSegment segment = sourceSegments[index];
                    int interval = intervals[index];
                    XYZ mid = DimensionCopyGeometry.SegmentMid(line, alongs, interval, whole: false);
                    segments.Add(new CopySegmentText(
                        interval,
                        OffsetFrom(mid, () => segment.TextPosition, line, tolerances),
#if REVIT2019
                        null,
#else
                        OffsetFrom(mid, () => segment.LeaderEndPosition, line, tolerances),
#endif
                        segment.Prefix ?? string.Empty,
                        segment.Suffix ?? string.Empty,
                        segment.Above ?? string.Empty,
                        segment.Below ?? string.Empty,
                        segment.ValueOverride ?? string.Empty));
                }

                return new CopyTextLayout(segments, null);
            }

            XYZ wholeMid = DimensionCopyGeometry.SegmentMid(line, alongs, 0, whole: true);
            segments.Add(new CopySegmentText(
                0,
                OffsetFrom(wholeMid, () => dimension.TextPosition, line, tolerances),
#if REVIT2019
                null,
#else
                OffsetFrom(wholeMid, () => dimension.LeaderEndPosition, line, tolerances),
#endif
                dimension.Prefix ?? string.Empty,
                dimension.Suffix ?? string.Empty,
                dimension.Above ?? string.Empty,
                dimension.Below ?? string.Empty,
                dimension.ValueOverride ?? string.Empty));
#if REVIT2019
            return new CopyTextLayout(segments, null);
#else
            return new CopyTextLayout(segments, dimension.HasLeader);
#endif
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// XY-смещение точки от середины сегмента; свойство, недоступное для этого размера, — null.
    /// Смещение вдоль линии в пределах TextFt обнуляется: штатный текст источника не должен читаться сдвинутым
    /// из-за приближённых привязок.
    /// </summary>
    private static XYZ? OffsetFrom(XYZ mid, Func<XYZ?> read, CopyLinePlan line, DimensionCopyTolerances tolerances)
    {
        try
        {
            if (read() is not XYZ point)
            {
                return null;
            }

            var offset = new XYZ(point.X - mid.X, point.Y - mid.Y, 0);
            double along = offset.DotProduct(line.Direction);
            return Math.Abs(along) <= tolerances.TextFt ? offset - (line.Direction * along) : offset;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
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
        out string detail,
        WallSubstitution? substitution = null)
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
        else if (!TryUnboundModel(curve, out model))
        {
            detail = "unbound line has no XY direction";
            return DimensionCopyStatus.Unsupported;
        }

        DimensionCopyStatus status = TryReadWitnesses(doc, model, dimension.References, out witnesses, out hosts, out detail, substitution);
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
    /// Ссылки на прочие элементы — unsupported-reference; при заданной <paramref name="substitution"/> вместо отказа берётся
    /// ближайшая грань стены в её радиусе (только для чтения источника: у созданных и существующих размеров подмены нет).
    /// Непланарные грани и грани не перпендикулярные линии — unsupported-reference.
    /// </summary>
    internal static DimensionCopyStatus TryReadWitnesses(
        Document doc,
        CopyLinePlan line,
        ReferenceArray references,
        out List<CopyWitness> witnesses,
        out List<CopyHostAxis> hosts,
        out string detail,
        WallSubstitution? substitution = null)
    {
        witnesses = [];
        hosts = [];
        detail = string.Empty;
        if (references.Size < 2)
        {
            detail = "references " + references.Size;
            return DimensionCopyStatus.Unsupported;
        }

        // Подмена не должна брать вторую грань стены, уже указанной в этом же размере: вышла бы толщина стены.
        var referencedWalls = new HashSet<long>();
        if (substitution is not null)
        {
            foreach (Reference reference in references)
            {
                if (doc.GetElement(reference.ElementId) is Wall)
                {
                    _ = referencedWalls.Add(ElementIdHelper.GetRaw(reference.ElementId));
                }
            }
        }

        foreach (Reference reference in references)
        {
            try
            {
                switch (doc.GetElement(reference.ElementId))
                {
                    case Wall wall when TryReadWallWitness(doc, line, wall, reference, out CopyWitness wallWitness, out CopyHostAxis wallAxis, out detail):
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
                    case Element other:
                        if (substitution is not null
                            && DimensionCopyWallSubstitution.TryRead(doc, line, other, reference, substitution, referencedWalls, out CopyWitness nearWitness, out CopyHostAxis nearAxis))
                        {
                            witnesses.Add(nearWitness);
                            AddHost(hosts, nearAxis);
                            detail = string.Empty;
                            break;
                        }

                        // Стена, которой нет среди целей (кривая, непригодная ссылка), здесь же: detail уже описывает отказ чтения.
                        if (other is not Wall)
                        {
                            detail = "reference " + reference.ElementId + " is not a wall or grid: " + DescribeReference(doc, other, reference);
                        }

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

    /// <summary>
    /// Источник читается как есть, без проверок стены: грань ссылки, а если её нет (ось/слой, соединённые стены) — ось стены.
    /// Отказ только без оси (<see cref="Autodesk.Revit.DB.LocationCurve"/> нет или нулевой длины).
    /// Substituted — геометрия приближена (ось вместо грани, хорда кривой стены, косая грань): значение копии может отличаться.
    /// </summary>
    internal static bool TryReadWallWitness(
        Document doc,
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
        if (wall.Location is not LocationCurve { Curve: { } location })
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": no location curve";
            return false;
        }

        XYZ start = location.GetEndPoint(0), end = location.GetEndPoint(1);
        if (CopyHostAxis.TryCreate(
                ElementIdHelper.GetRaw(wall.Id),
                isGrid: false,
                new XYZ(start.X, start.Y, 0),
                new XYZ(end.X, end.Y, 0),
                WallWidth(wall),
                MinimumLineFt) is not { } wallAxis)
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": zero-length axis";
            return false;
        }

        // Ссылка на ось/слой стены геометрии не имеет: место берётся с оси; грань цели ищется на том же месте.
        PlanarFace? face = wall.GetGeometryObjectFromReference(reference) as PlanarFace;
        (double along, double offsetMin, double offsetMax) = DimensionCopyWallSubstitution.FaceSpan(line, face is null ? [start, end] : PlanLineDimensioner.GetFaceCorners(face));
        host = wallAxis;
        witness = new CopyWitness(
            ElementIdHelper.GetRaw(wall.Id),
            IsGrid: false,
            along,
            (offsetMin + offsetMax) / 2,
            (offsetMax - offsetMin) / 2,
            Substituted: face is null || location is not Line || !VectorHelper.IsParallel(face.FaceNormal, line.Direction));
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

        if (DimensionCopyGeometry.CrossingAlong(line, gridAxis.Start, gridAxis.Direction, gridAxis.Length, bounded: false) is not double along)
        {
            detail = "grid " + grid.Id + ": no intersection with the line";
            return false;
        }

        host = gridAxis;
        witness = new CopyWitness(ElementIdHelper.GetRaw(grid.Id), IsGrid: true, along, 0);
        return true;
    }

    /// <summary>
    /// Что за ссылка не прошла разбор: элемент, тип геометрии по ссылке (PlanarFace, CylindricalFace, Line, Edge, null),
    /// вид ссылки Revit и стабильное представление. Нужно, чтобы по логу подобрать способ копирования такой ссылки.
    /// </summary>
    private static string DescribeReference(Document doc, Element element, Reference reference)
    {
        try
        {
            string geometry = element.GetGeometryObjectFromReference(reference)?.GetType().Name ?? "null";
            return $"{element.GetType().Name} '{element.Name}' category '{element.Category?.Name}', geometry {geometry}, "
                + $"reference type {reference.ElementReferenceType}, stable '{reference.ConvertToStableRepresentation(doc)}'";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return $"{element.GetType().Name} '{element.Name}': reference not describable ({ex.Message})";
        }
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

    /// <summary>Пропущенный источник; <paramref name="line"/> — его линия, чтобы на месте пропуска можно было нарисовать маркер.</summary>
    private static CopyChainSource Skipped(long dimensionId, string uniqueId, long typeId, string detail, CopyLinePlan? line)
        => new(dimensionId, uniqueId, typeId, line, [], [], [], DimensionCopyStatus.Unsupported, detail);

    /// <summary>Unbound-линия: концов нет, модель — Origin и XY-направление с пробной длиной.</summary>
    private static bool TryUnboundModel(Line curve, out CopyLinePlan model)
    {
        double projection = Math.Sqrt((curve.Direction.X * curve.Direction.X) + (curve.Direction.Y * curve.Direction.Y));
        if (projection < DimensionCopyTolerances.SemanticEpsilon)
        {
            model = default;
            return false;
        }

        XYZ unit = new(curve.Direction.X / projection, curve.Direction.Y / projection, 0);
        model = new CopyLinePlan(new XYZ(curve.Origin.X, curve.Origin.Y, 0), unit, UnboundProbeFt);
        return true;
    }

    /// <summary>
    /// Линия размера источника без привязок (для маркера пропуска). Bound — по концам. Unbound-линия концов не имеет:
    /// протяжённость — по Origin сегментов (или размера) ± половина измеренной длины; сегмент без значения даёт точку.
    /// Это приближение: Origin считается точкой на линии. Нечитаемое даёт null.
    /// </summary>
    internal static CopyLinePlan? ReadPlainLine(Dimension dimension)
    {
        try
        {
            if (dimension.Curve is not Line curve)
            {
                return null;
            }

            if (curve.IsBound)
            {
                return CopyLinePlan.TryCreate(curve.GetEndPoint(0), curve.GetEndPoint(1), MinimumLineFt);
            }

            if (!TryUnboundModel(curve, out CopyLinePlan frame))
            {
                return null;
            }

            List<(double Along, double Half)> parts = [];
            if (dimension.NumberOfSegments > 1)
            {
                foreach (DimensionSegment segment in dimension.Segments)
                {
                    parts.Add((frame.Along(segment.Origin), (segment.Value ?? 0) / 2));
                }
            }
            else
            {
                parts.Add((frame.Along(dimension.Origin), (dimension.Value ?? 0) / 2));
            }

            return DimensionCopyGeometry.LineFromExtent(frame, parts, MinimumLineFt);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }
}
