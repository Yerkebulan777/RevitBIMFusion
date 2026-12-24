using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>Trims a wall of the active model where its geometry cannot be joined with a wall or floor.</summary>
internal static class ClashWallTrimTask
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashWallTrimTask));

    /// <summary>A rectangle on the wall's facade: U along the location line from its start, Z up.</summary>
    private readonly record struct Facade(double MinU, double MaxU, double MinZ, double MaxZ)
    {
        public (double MinU, double MaxU, double MinZ, double MaxZ) Sides => (MinU, MaxU, MinZ, MaxZ);
    }

    /// <param name="request">The wall to trim comes first, what cuts it second.</param>
    public static ClashFixResult Execute(ClashWallFixRequest request)
    {
        (Document document, ClashOpeningElement target, ClashOpeningElement cutter, ClashWallGroupSettings? groups, ClashOpeningSettings settings, string clash) = request;
        var wall = (Wall)target.Element;
        if (groups is not null && !ClashWallScanHandler.IsCut(groups, ClashHostKind.Wall, wall, cutter, request.ElementType))
        {
            return ClashFixResult.Skipped("Конструкция или тип элемента не в группе «Авто».");
        }
        if (WallRefusal(wall, cutter) is { } refusal)
        {
            return ClashFixResult.Skipped(refusal);
        }
        var location = (LocationCurve)wall.Location;
        var line = (Line)location.Curve;

        try
        {
            using ExtractedElementGeometry own = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(wall);
            using ExtractedElementGeometry other =
                ClashGeometryExtractor.ExtractElementSolidsAndMeshes(cutter.Element, cutter.ToProject);
            if (ClashWallJoinTask.Overlap(own, other) is not { } overlap)
            {
                return ClashFixResult.Skipped("Не удалось проверить пересечение элементов.");
            }

            var pieces = new List<Solid>();
            try
            {
                double volume = overlap.Sum(solid => Math.Abs(solid.Volume));
                if (volume <= ClashOpeningGeometry.MinimumIntersectionVolume)
                {
                    return new ClashFixResult(ClashFixOutcome.AlreadyCurrent, "Пересечения уже нет.");
                }
                foreach (Solid solid in overlap.Where(item => Math.Abs(item.Volume) > ClashOpeningGeometry.MinimumIntersectionVolume))
                {
                    pieces.AddRange(SolidUtils.SplitVolumes(solid));
                }

                XYZ origin = line.GetEndPoint(0);
                var shapes = new List<(Facade Facade, double Area, Box3D Box)>(pieces.Count);
                var faces = new List<PlanarFace>();
                foreach (Solid piece in pieces)
                {
                    (double frontArea, XYZ front) = FaceArea(piece, wall.Orientation);
                    (double backArea, XYZ back) = FaceArea(piece, wall.Orientation.Negate());
                    XYZ offset = front - back;
                    double shift = (offset - (wall.Orientation * offset.DotProduct(wall.Orientation))).GetLength();
                    if (!ClashWallJoinRules.IsPrism(Math.Abs(piece.Volume), frontArea, backArea, shift, wall.Width))
                    {
                        _logger.LogInformation(
                            "Clash {Clash}: not a prism: wall={Wall}, width={Width:F0} mm, depth={Depth:F1} mm, "
                            + "back/front={Ratio:F3}, shift={Shift:F1} mm, pieces={Pieces}",
                            clash, ElementIdHelper.GetRaw(wall.Id), UnitManager.FootToMm(wall.Width),
                            UnitManager.FootToMm(Math.Abs(piece.Volume) / frontArea), backArea / frontArea,
                            UnitManager.FootToMm(shift), pieces.Count);
                        return ClashFixResult.Skipped("Пересечение неполное или под углом: исправьте вручную.");
                    }

                    Facade facade = Project([piece], origin, line.Direction);
                    if (ClashWallJoinRules.ExceedsTrim(facade.MaxU - facade.MinU, facade.MaxZ - facade.MinZ,
                            UnitManager.MmToFoot(settings.MaxTrimMm)))
                    {
                        return ClashFixResult.Skipped(TooDeep(settings));
                    }
                    shapes.Add((facade, frontArea, Bounds(Points(piece))));
                    // The longer face covers a mitred end; the shorter one would leave a sliver.
                    faces.AddRange(Facing(piece, backArea > frontArea ? wall.Orientation.Negate() : wall.Orientation));
                }

                FamilyInstance[] inserts = Inserts(document, wall);
                if (inserts.Any(insert => Touches(insert, shapes.Select(shape => shape.Box))))
                {
                    return ClashFixResult.Skipped("Пересечение задевает вставку стены: исправьте вручную.");
                }

                Facade whole = Project(own.Solids, origin, line.Direction);
                ClashWallFit fit = shapes.Count == 1 && !HasSketch(wall)
                    ? ClashWallJoinRules.Fit(whole.Sides, shapes[0].Facade.Sides, shapes[0].Area,
                        document.Application.ShortCurveTolerance)
                    : ClashWallFit.None;
                double maxTrim = UnitManager.MmToFoot(settings.MaxTrimMm);
                if (shapes.Count == 0)
                {
                    return ClashFixResult.Skipped("Не удалось измерить пересечение.");
                }
                Facade strip = shapes[0].Facade;
                double height = fit == ClashWallFit.Bottom ? strip.MaxZ - whole.MinZ : whole.MaxZ - strip.MinZ;
                double length = fit == ClashWallFit.Start ? strip.MaxU : line.Length - strip.MinU;
                if (fit != ClashWallFit.None && !ClashWallJoinRules.WithinTrimLimit(fit, length, height, maxTrim))
                {
                    return ClashFixResult.Skipped(TooDeep(settings));
                }

                XYZ end = line.GetEndPoint(1);
                XYZ direction = line.Direction;
                bool PositionPreserved()
                {
                    if (wall.Location is not LocationCurve { Curve: Line current }
                        || !current.Direction.IsAlmostEqualTo(direction))
                    {
                        return false;
                    }
                    XYZ startDelta = current.GetEndPoint(0) - origin;
                    XYZ endDelta = end - current.GetEndPoint(1);
                    return Allowed(startDelta, ClashWallFit.Start) && Allowed(endDelta, ClashWallFit.End);
                }

                bool Allowed(XYZ delta, ClashWallFit side) =>
                    delta.IsZeroLength() || (fit == side && delta.GetLength() <= maxTrim
                        && delta.Normalize().IsAlmostEqualTo(direction));

                double expected = own.Solids.Sum(solid => Math.Abs(solid.Volume)) - volume;
                if (fit is ClashWallFit.None or ClashWallFit.Bottom)
                {
                    return IsAttached(wall)
                        ? ClashFixResult.Skipped("Верх или низ стены присоединён: исправьте вручную.")
                        : ClashWallProfileTask.Execute(
                            document, wall, faces, () => PositionPreserved() && IsTrimmed(wall, other, expected, volume, ClashWallJoinRules.PrismTolerance), clash);
                }

                string? reason = null;
                ElementId? id = ClashOpeningTransaction.RunTransaction(
                    document,
                    "Подгонка стены по коллизии",
                    "Revit не изменил стену.",
                    () =>
                    {
                        reason = Apply(document, wall, location, fit, whole, shapes[0].Facade, inserts);
                        if (reason is not null)
                        {
                            return null;
                        }
                        document.Regenerate();
                        if (PositionPreserved() && IsTrimmed(wall, other, expected, volume, ClashWallJoinRules.SizeTolerance))
                        {
                            return wall.Id;
                        }
                        reason = "Подрезка не помогла или срезала лишнее и отменена.";
                        return null;
                    },
                    rollBackCutFailures: true);

                if (id is null)
                {
                    return ClashFixResult.Skipped(reason ?? "Revit не изменил стену.");
                }

                _logger.LogInformation("Clash {Clash}: wall trimmed: wall={Wall}, fit={Fit}",
                    clash, ElementIdHelper.GetRaw(wall.Id), fit);
                return new ClashFixResult(ClashFixOutcome.Trimmed,
                    fit == ClashWallFit.Top ? "Высота стены уменьшена." : "Стена укорочена.", id);
            }
            finally
            {
                pieces.ForEach(piece => piece.Dispose());
                overlap.ForEach(solid => solid.Dispose());
            }
        }
        catch (Exception ex) when (ex is ClashOpeningException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            _logger.LogWarning(ex, "Clash {Clash}: wall not trimmed: {Reason}; {Details}",
                clash, ex.Message, (ex as ClashOpeningException)?.Details);
            return ClashFixResult.Skipped(ex is ClashOpeningException ? ex.Message : "Не удалось подрезать стену.");
        }
    }

    /// <summary>Why a press would refuse to trim, as far as the preview can tell; null when it would not.</summary>
    public static string? PreviewRefusal(Wall wall, ClashOpeningElement cutter, IEnumerable<Solid> overlap, ClashOpeningSettings settings)
    {
        if (WallRefusal(wall, cutter) is { } refusal)
        {
            return refusal;
        }
        return ExceedsTrimLimit(wall, overlap, settings) ? TooDeep(settings) : null;
    }

    private static string TooDeep(ClashOpeningSettings settings) => $"Глубина подрезки превышает {settings.MaxTrimMm} мм.";

    // What rules the wall out before its overlap is measured.
    private static string? WallRefusal(Wall wall, ClashOpeningElement cutter)
    {
        if (wall.IsStackedWallMember || wall.GroupId != ElementId.InvalidElementId)
        {
            return "Стена в группе или составной стене: исправьте вручную.";
        }
        if (wall.Location is not LocationCurve { Curve: Line line })
        {
            return "Непрямая стена: исправьте вручную.";
        }
        return IsParallelWall(cutter, line.Direction) ? "Параллельная стена: исправьте вручную." : null;
    }

    private static bool ExceedsTrimLimit(Wall wall, IEnumerable<Solid> overlap, ClashOpeningSettings settings)
    {
        var line = (Line)((LocationCurve)wall.Location).Curve;

        double max = UnitManager.MmToFoot(settings.MaxTrimMm);
        bool exceeds = false;
        try
        {
            XYZ origin = line.GetEndPoint(0);
            foreach (Solid solid in overlap.Where(item => Math.Abs(item.Volume) > ClashOpeningGeometry.MinimumIntersectionVolume))
            {
                foreach (Solid piece in SolidUtils.SplitVolumes(solid))
                {
                    Facade facade = Project([piece], origin, line.Direction);
                    exceeds |= ClashWallJoinRules.ExceedsTrim(facade.MaxU - facade.MinU, facade.MaxZ - facade.MinZ, max);
                    piece.Dispose();
                }
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            // The press checks again and reports.
            _logger.LogWarning(ex, "Wall {Wall}: trim depth cannot be measured", ElementIdHelper.GetRaw(wall.Id));
        }
        return exceeds;
    }

    private static bool IsParallelWall(ClashOpeningElement cutter, XYZ direction)
    {
        if (cutter.Element is not Wall { Location: LocationCurve { Curve: Line line } })
        {
            return false;
        }
        XYZ other = cutter.ToProjectVector(line.Direction);
        return other.CrossProduct(direction).GetLength() < 1e-3;
    }

    // Changes the parameter; the reason it cannot, else null.
    private static string? Apply(Document document, Wall wall, LocationCurve location, ClashWallFit fit,
        Facade whole, Facade overlap, FamilyInstance[] inserts)
    {
        bool hasTopLevel = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE).AsElementId() != ElementId.InvalidElementId;
        if (fit == ClashWallFit.Top)
        {
            if (wall.get_Parameter(BuiltInParameter.WALL_TOP_IS_ATTACHED).AsInteger() != 0)
            {
                return "Верх стены присоединён: исправьте вручную.";
            }
            Add(wall, hasTopLevel ? BuiltInParameter.WALL_TOP_OFFSET : BuiltInParameter.WALL_USER_HEIGHT_PARAM,
                overlap.MinZ - whole.MaxZ);
            return null;
        }
        if (fit is not (ClashWallFit.Start or ClashWallFit.End))
        {
            return "Подрезка возможна только по профилю.";
        }

        var before = inserts.Select(insert => (insert.Location as LocationPoint)?.Point).ToArray();
        int end = fit == ClashWallFit.Start ? 0 : 1;
        var line = (Line)location.Curve;
        XYZ start = line.GetEndPoint(0);
        XYZ finish = line.GetEndPoint(1);
        XYZ direction = line.Direction;
        WallUtils.DisallowWallJoinAtEnd(wall, end);
        document.Regenerate();

        location.Curve = fit == ClashWallFit.Start
            ? Line.CreateBound(start + (direction * overlap.MaxU), finish)
            : Line.CreateBound(start, start + (direction * overlap.MinU));
        document.Regenerate();

        bool moved = inserts.Select(insert => (insert.Location as LocationPoint)?.Point)
            .Zip(before, (now, was) => now is not null && was is not null && !now.IsAlmostEqualTo(was))
            .Any(changed => changed);
        return moved ? "Вставки стены сместятся: исправьте вручную." : null;
    }

    private static bool IsAttached(Wall wall) =>
        wall.get_Parameter(BuiltInParameter.WALL_TOP_IS_ATTACHED).AsInteger() != 0
        || wall.get_Parameter(BuiltInParameter.WALL_BOTTOM_IS_ATTACHED).AsInteger() != 0;

    private static void Add(Wall wall, BuiltInParameter id, double delta)
    {
        Parameter parameter = wall.get_Parameter(id);
        parameter.Set(parameter.AsDouble() + delta);
    }

    // The clash is gone and the wall lost the overlap, no more: within the tolerance of it.
    private static bool IsTrimmed(Wall wall, ExtractedElementGeometry other, double expected, double overlapVolume, double tolerance)
    {
        using ExtractedElementGeometry after = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(wall);
        if (ClashWallJoinTask.Overlap(after, other) is not { } left)
        {
            return false;
        }
        double common = left.Sum(solid => Math.Abs(solid.Volume));
        left.ForEach(solid => solid.Dispose());
        return common <= ClashOpeningGeometry.MinimumIntersectionVolume
            && Math.Abs(after.Solids.Sum(solid => Math.Abs(solid.Volume)) - expected) <= tolerance * overlapVolume;
    }

    // A wall with an edited profile has a sketch; parameters no longer describe its outline.
    private static bool HasSketch(Wall wall)
    {
        using var filter = new ElementClassFilter(typeof(Sketch));
        return wall.GetDependentElements(filter).Count > 0;
    }

    private static FamilyInstance[] Inserts(Document document, Wall wall)
    {
        using var collector = new FilteredElementCollector(document);
        var found = new HashSet<ElementId>(wall.FindInserts(true, true, true, true));
        return collector.OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
            .Where(instance => found.Contains(instance.Id) || instance.Host?.Id == wall.Id)
            .ToArray();
    }

    private static bool Touches(Element insert, IEnumerable<Box3D> overlaps)
    {
        using BoundingBoxXYZ? box = insert.get_BoundingBox(null);
        if (box is null)
        {
            return false;
        }
        Box3D bounds = Bounds([box.Min, box.Max]);
        return overlaps.Any(overlap => ClashOpeningSizing.Overlaps(bounds, overlap));
    }

    // The area of the faces looking along the normal, and their area-weighted centre.
    private static (double Area, XYZ Center) FaceArea(Solid solid, XYZ normal)
    {
        double area = 0;
        XYZ weighted = XYZ.Zero;
        foreach (PlanarFace face in Facing(solid, normal))
        {
            using Mesh mesh = face.Triangulate();
            for (int i = 0; i < mesh.NumTriangles; i++)
            {
                MeshTriangle triangle = mesh.get_Triangle(i);
                XYZ a = triangle.get_Vertex(0);
                XYZ b = triangle.get_Vertex(1);
                XYZ c = triangle.get_Vertex(2);
                double part = (b - a).CrossProduct(c - a).GetLength() / 2;
                area += part;
                weighted += (a + b + c) * (part / 3);
            }
        }
        return (area, area > 0 ? weighted / area : XYZ.Zero);
    }

    private static IEnumerable<PlanarFace> Facing(Solid solid, XYZ normal) =>
        solid.Faces.OfType<PlanarFace>().Where(face => face.FaceNormal.IsAlmostEqualTo(normal));

    private static IEnumerable<XYZ> Points(Solid solid) =>
        solid.Edges.Cast<Edge>().SelectMany(edge => edge.Tessellate());

    private static Facade Project(IEnumerable<Solid> solids, XYZ origin, XYZ direction)
    {
        XYZ[] points = solids.SelectMany(Points).ToArray();
        double[] u = points.Select(point => (point - origin).DotProduct(direction)).ToArray();
        return new Facade(u.Min(), u.Max(), points.Min(point => point.Z), points.Max(point => point.Z));
    }

    private static Box3D Bounds(IEnumerable<XYZ> points)
    {
        XYZ[] all = points.ToArray();
        return new Box3D(all.Min(p => p.X), all.Min(p => p.Y), all.Min(p => p.Z),
            all.Max(p => p.X), all.Max(p => p.Y), all.Max(p => p.Z));
    }
}
