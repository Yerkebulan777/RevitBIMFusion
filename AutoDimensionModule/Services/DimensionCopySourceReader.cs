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
            substituteRadiusFt: tolerances.PositionFt);
        if (status != DimensionCopyStatus.Ready)
        {
            return Skipped(dimensionId, dimension.UniqueId, typeId, detail, ReadPlainLine(dimension));
        }

        IReadOnlyList<double> intervals = DimensionCopyGeometry.Intervals(DimensionCopyGeometry.Along(witnesses));
        ReadMeasured(dimension, out IReadOnlyList<double> reported, out double? whole);

        status = DimensionCopyGeometry.ValidateMeasurements(intervals, reported, whole, tolerances, out detail, witnesses);
        return status == DimensionCopyStatus.Ready
            ? new CopyChainSource(
                dimensionId,
                dimension.UniqueId,
                typeId,
                line,
                witnesses,
                hosts,
                intervals,
                DimensionCopyStatus.Ready,
                string.Empty,
                ReadText(dimension))
            : Skipped(dimensionId, dimension.UniqueId, typeId, detail, ReadPlainLine(dimension));
    }

    /// <summary>
    /// Раскладка текста: по сегменту (у единичного размера — сам размер) смещения текста и выноски
    /// от Origin и надписи. Нечитаемое свойство даёт null/пустую строку, а не отказ всей цепочки.
    /// </summary>
    internal static CopyTextLayout? ReadText(Dimension dimension)
    {
        try
        {
            var segments = new List<CopySegmentText>();
            if (dimension.NumberOfSegments > 1)
            {
                foreach (DimensionSegment segment in dimension.Segments)
                {
                    XYZ origin = segment.Origin;
                    segments.Add(new CopySegmentText(
                        Flat(origin),
                        OffsetFrom(origin, () => segment.TextPosition),
#if REVIT2019
                        null,
#else
                        OffsetFrom(origin, () => segment.LeaderEndPosition),
#endif
                        segment.Prefix ?? string.Empty,
                        segment.Suffix ?? string.Empty,
                        segment.Above ?? string.Empty,
                        segment.Below ?? string.Empty,
                        segment.ValueOverride ?? string.Empty));
                }

                return new CopyTextLayout(segments, null);
            }

            XYZ wholeOrigin = dimension.Origin;
            segments.Add(new CopySegmentText(
                Flat(wholeOrigin),
                OffsetFrom(wholeOrigin, () => dimension.TextPosition),
#if REVIT2019
                null,
#else
                OffsetFrom(wholeOrigin, () => dimension.LeaderEndPosition),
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

    private static XYZ Flat(XYZ point) => new(point.X, point.Y, 0);

    /// <summary>XY-смещение точки от Origin; свойство, недоступное для этого размера, — null.</summary>
    private static XYZ? OffsetFrom(XYZ origin, Func<XYZ?> read)
    {
        try
        {
            return read() is XYZ point ? new XYZ(point.X - origin.X, point.Y - origin.Y, 0) : null;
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
        double substituteRadiusFt = 0)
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

        DimensionCopyStatus status = TryReadWitnesses(doc, model, dimension.References, out witnesses, out hosts, out detail, substituteRadiusFt);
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
    /// Ссылки на прочие элементы — unsupported-reference; при <paramref name="substituteRadiusFt"/> &gt; 0 вместо отказа берётся
    /// ближайшая грань стены в этом радиусе (только для чтения источника: у созданных и существующих размеров подмены нет).
    /// Непланарные грани и грани не перпендикулярные линии — unsupported-reference.
    /// </summary>
    internal static DimensionCopyStatus TryReadWitnesses(
        Document doc,
        CopyLinePlan line,
        ReferenceArray references,
        out List<CopyWitness> witnesses,
        out List<CopyHostAxis> hosts,
        out string detail,
        double substituteRadiusFt = 0)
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
        if (substituteRadiusFt > 0)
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
                    case Wall wall:
                        if (!TryReadWallWitness(doc, line, wall, reference, out CopyWitness wallWitness, out CopyHostAxis wallAxis, out detail, axisFallback: substituteRadiusFt > 0))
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
                    case Element other:
                        if (substituteRadiusFt > 0
                            && TryReadNearestWallWitness(doc, line, other, reference, substituteRadiusFt, referencedWalls, out CopyWitness nearWitness, out CopyHostAxis nearAxis))
                        {
                            witnesses.Add(nearWitness);
                            AddHost(hosts, nearAxis);
                            break;
                        }

                        detail = "reference " + reference.ElementId + " is not a wall or grid: " + DescribeReference(doc, other, reference);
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

        // Две ссылки на одну стену могли подмениться на одну и ту же грань: размер нулевой длины.
        for (int index = 1; index < witnesses.Count; index++)
        {
            if ((witnesses[index].Substituted || witnesses[index - 1].Substituted)
                && Math.Abs(witnesses[index].Along - witnesses[index - 1].Along) < DimensionCopyTolerances.MinimumSegmentFt)
            {
                detail = "substituted wall faces coincide";
                return DimensionCopyStatus.Unsupported;
            }
        }

        return DimensionCopyStatus.Ready;
    }

    private static bool TryReadWallWitness(
        Document doc,
        CopyLinePlan line,
        Wall wall,
        Reference reference,
        out CopyWitness witness,
        out CopyHostAxis host,
        out string detail,
        bool axisFallback = false)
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

        // Ссылка на ось/слой стены (геометрии у неё нет, например у соединённых стен): при axisFallback место берётся с оси стены.
        bool onAxis = axisFallback && wall.GetGeometryObjectFromReference(reference) is not PlanarFace;
        PlanarFace? face = null;
        if (!onAxis)
        {
            if (wall.GetGeometryObjectFromReference(reference) is not PlanarFace planar)
            {
                detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": reference is not a planar face: " + DescribeReference(doc, wall, reference);
                return false;
            }

            face = planar;
        }

        XYZ faceNormal = face?.FaceNormal ?? new XYZ(-location.Direction.Y, location.Direction.X, 0);
        if (!VectorHelper.IsParallel(faceNormal, line.Direction))
        {
            detail = "wall " + ElementIdHelper.GetRaw(wall.Id) + ": " + (onAxis ? "axis" : "face") + " is not perpendicular to the line";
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

        // Интервал грани поперёк линии: по нему грань цели ищется на том же месте, без сравнения стен.
        (double along, double offsetMin, double offsetMax) = FaceSpan(
            line,
            face is null ? [location.GetEndPoint(0), location.GetEndPoint(1)] : PlanLineDimensioner.GetFaceCorners(face));
        host = wallAxis;
        witness = new CopyWitness(
            ElementIdHelper.GetRaw(wall.Id),
            IsGrid: false,
            along,
            (offsetMin + offsetMax) / 2,
            (offsetMax - offsetMin) / 2,
            Substituted: onAxis);
        return true;
    }

    /// <summary>Положение грани в координатах линии: плоскость (Along) и интервал поперёк линии.</summary>
    private static (double Along, double OffsetMin, double OffsetMax) FaceSpan(CopyLinePlan line, XYZ[] corners)
    {
        double offsetMin = double.MaxValue, offsetMax = double.MinValue;
        foreach (XYZ corner in corners)
        {
            double offset = line.Offset(corner);
            offsetMin = Math.Min(offsetMin, offset);
            offsetMax = Math.Max(offsetMax, offset);
        }

        return (line.Along(PlanarMath.Centroid(corners)), offsetMin, offsetMax);
    }

    /// <summary>
    /// Углы «места» не-стены: плоская грань, параллельная линии (если ссылка её даёт), иначе габарит самого элемента
    /// (опорная плоскость, кривая, уровень и т. п.). Нет ни того, ни другого — null.
    /// </summary>
    private static XYZ[]? SourceCorners(Element element, Reference reference, CopyLinePlan line)
    {
        try
        {
            if (element.GetGeometryObjectFromReference(reference) is PlanarFace face && VectorHelper.IsParallel(face.FaceNormal, line.Direction))
            {
                return PlanLineDimensioner.GetFaceCorners(face);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Ссылка без геометрии (опорная плоскость и т. п.): используется габарит элемента.
        }

        if (element.get_BoundingBox(null) is not { } box)
        {
            return null;
        }

        Transform transform = box.Transform;
        return
        [
            transform.OfPoint(new XYZ(box.Min.X, box.Min.Y, box.Min.Z)),
            transform.OfPoint(new XYZ(box.Max.X, box.Min.Y, box.Min.Z)),
            transform.OfPoint(new XYZ(box.Max.X, box.Max.Y, box.Min.Z)),
            transform.OfPoint(new XYZ(box.Min.X, box.Max.Y, box.Min.Z)),
            transform.OfPoint(new XYZ(box.Min.X, box.Min.Y, box.Max.Z)),
            transform.OfPoint(new XYZ(box.Max.X, box.Min.Y, box.Max.Z)),
            transform.OfPoint(new XYZ(box.Max.X, box.Max.Y, box.Max.Z)),
            transform.OfPoint(new XYZ(box.Min.X, box.Max.Y, box.Max.Z)),
        ];
    }

    /// <summary>
    /// Ссылка на не-стену (колонна, семейство, опорная плоскость): берётся её грань (или габарит, см. <see cref="SourceCorners"/>) и ближайшая к ней
    /// по линии грань стены, перекрывающая её поперёк. Дальше <paramref name="radius"/> стена не ищется;
    /// стены из <paramref name="excludedWalls"/> (уже указаны в этом размере) пропускаются.
    /// </summary>
    private static bool TryReadNearestWallWitness(
        Document doc,
        CopyLinePlan line,
        Element element,
        Reference reference,
        double radius,
        HashSet<long> excludedWalls,
        out CopyWitness witness,
        out CopyHostAxis host)
    {
        witness = default;
        host = default;
        if (SourceCorners(element, reference, line) is not { } corners)
        {
            return false;
        }

        (double along, double offsetMin, double offsetMax) = FaceSpan(line, corners);
        XYZ low = corners[0], high = corners[0];
        foreach (XYZ corner in corners)
        {
            low = new XYZ(Math.Min(low.X, corner.X), Math.Min(low.Y, corner.Y), Math.Min(low.Z, corner.Z));
            high = new XYZ(Math.Max(high.X, corner.X), Math.Max(high.Y, corner.Y), Math.Max(high.Z, corner.Z));
        }

        XYZ pad = new(radius, radius, 0);
        Outline outline = new(low - pad, high + pad);

        var candidates = new List<(Wall Wall, Reference Reference)>();
        var plans = new List<CopyFacePlan>();
        foreach (Wall wall in new FilteredElementCollector(doc).OfClass(typeof(Wall)).WherePasses(new BoundingBoxIntersectsFilter(outline)))
        {
            if (excludedWalls.Contains(ElementIdHelper.GetRaw(wall.Id)))
            {
                continue;
            }

            foreach (Reference sideReference in PlanLineDimensioner.CollectSideFaceReferences(wall))
            {
                if (wall.GetGeometryObjectFromReference(sideReference) is not PlanarFace face
                    || !VectorHelper.IsParallel(face.FaceNormal, line.Direction))
                {
                    continue;
                }

                (double faceAlong, double faceMin, double faceMax) = FaceSpan(line, PlanLineDimensioner.GetFaceCorners(face));
                candidates.Add((wall, sideReference));
                plans.Add(new CopyFacePlan(ElementIdHelper.GetRaw(wall.Id), faceAlong, faceMin, faceMax));
            }
        }

        // Ближайшая грань может оказаться непригодной (тонкая, кривая стена): берётся следующая по расстоянию.
        foreach (int index in DimensionCopyGeometry.OrderNearestFaces(along, offsetMin, offsetMax, radius, plans))
        {
            if (TryReadWallWitness(doc, line, candidates[index].Wall, candidates[index].Reference, out witness, out host, out _))
            {
                witness = witness with { Substituted = true };
                return true;
            }
        }

        witness = default;
        host = default;
        return false;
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
