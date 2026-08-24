using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>
/// Утилиты для создания линейных размеров и размерных цепочек на основе геометрии элементов.
/// </summary>
public static class DimensionHelper
{
    private const double Epsilon = 1e-9;

    /// <summary>Создает размер по линии и массиву геометрических ссылок с опциональным смещением.</summary>
    public static Dimension? CreateDimension(View view, Line line, ReferenceArray references, DimensionType? dimensionType = null, XYZ? offset = null, ILogger? logger = null)
    {
        if (view is null || line is null || references is null || references.Size < 2 || !line.IsBound || line.Length < Epsilon)
        {
            logger?.LogWarning("Создание размера отменено: некорректные параметры (ссылок: {Count})", references?.Size ?? 0);
            return null;
        }

        Document doc = view.Document;
        try
        {
            if (doc.IsModifiable)
            {
                return CreateAndMoveDimension(doc, view, line, references, dimensionType, offset);
            }

            using Transaction transaction = new(doc, "Создать размер");
            if (transaction.Start() != TransactionStatus.Started)
            {
                logger?.LogWarning("Не удалось открыть транзакцию создания размера");
                return null;
            }

            Dimension? dimension = CreateAndMoveDimension(doc, view, line, references, dimensionType, offset);
            _ = transaction.Commit();
            return dimension;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning("Не удалось создать размер: {Message}", ex.Message);
            return null;
        }
    }

    /// <summary>Создает размер по линии и коллекции ссылок с опциональным смещением.</summary>
    public static Dimension? CreateDimension(View view, Line line, IEnumerable<Reference> references, DimensionType? dimensionType = null, XYZ? offset = null, ILogger? logger = null)
    {
        var array = new ReferenceArray();
        foreach (Reference reference in references)
        {
            if (reference is not null)
            {
                array.Append(reference);
            }
        }

        return CreateDimension(view, line, array, dimensionType, offset, logger);
    }

    /// <summary>Создает размер между двумя геометрическими ссылками.</summary>
    public static Dimension? CreateDimensionBetween(View view, Line line, Reference first, Reference second, DimensionType? dimensionType = null, XYZ? offset = null, ILogger? logger = null)
    {
        var array = new ReferenceArray();
        array.Append(first);
        array.Append(second);
        return CreateDimension(view, line, array, dimensionType, offset, logger);
    }

    /// <summary>Извлекает габариты сечения колонны (SizeX, SizeY) в футах из swept profile семейства.</summary>
    public static (double SizeX, double SizeY) GetColumnProfileSize(FamilyInstance column)
    {
        double sizeX = 0;
        double sizeY = 0;

        Profile profile = column.GetSweptProfile().GetSweptProfile();
        foreach (Curve curve in profile.Curves)
        {
            if (curve is not Line line)
            {
                continue;
            }

            if (VectorHelper.IsParallel(line.Direction, XYZ.BasisX))
            {
                sizeX = line.Length;
            }
            else if (VectorHelper.IsParallel(line.Direction, XYZ.BasisY))
            {
                sizeY = line.Length;
            }
        }

        return (sizeX, sizeY);
    }

    /// <summary>Возвращает плоские грани колонны, чья нормаль параллельна targetDirection.</summary>
    public static List<Face> GetColumnFaces(FamilyInstance column, XYZ targetDirection, Options? geometryOptions = null)
    {
        var result = new List<Face>();
        if (targetDirection.IsZeroLength())
        {
            return result;
        }

        XYZ direction = targetDirection.Normalize();
        // WHY: caller может передать общий Options (ColumnDimensionModule делит один инстанс на весь прогон) — dispose только своего.
        bool ownsOptions = geometryOptions is null;
        Options options = geometryOptions ?? new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        try
        {
            GeometryElement? geometry = column.get_Geometry(options);
            if (geometry is null)
            {
                return result;
            }

            foreach (GeometryObject geometryObject in geometry)
            {
                if (geometryObject is not GeometryInstance instance)
                {
                    continue;
                }

                Transform transform = instance.Transform;
                GeometryElement symbolGeometry = instance.GetSymbolGeometry();

                if (symbolGeometry.Any())
                {
                    CollectSymbolFaces(symbolGeometry, transform, direction, result);
                }
                else
                {
                    CollectInstanceFaces(geometry, direction, result);
                }
            }

            return result;
        }
        finally
        {
            if (ownsOptions)
            {
                options.Dispose();
            }
        }
    }

    /// <summary>Возвращает ReferenceArray для граней колонны, нормаль которых параллельна targetDirection.</summary>
    public static ReferenceArray GetColumnFaceReferences(FamilyInstance column, XYZ targetDirection, Options? geometryOptions = null)
    {
        var references = new ReferenceArray();
        foreach (Face face in GetColumnFaces(column, targetDirection, geometryOptions))
        {
            if (face.Reference is not null)
            {
                references.Append(face.Reference);
            }
        }

        return references;
    }

    /// <summary>Возвращает массив ссылок на плоские грани стены, нормаль которых параллельна targetNormal.</summary>
    public static ReferenceArray GetWallFaceReferences(Wall wall, XYZ targetNormal, Line clipTo, Options? geometryOptions = null)
    {
        var references = new ReferenceArray();
        if (wall is null || targetNormal.IsZeroLength())
        {
            return references;
        }

        XYZ normal = targetNormal.Normalize();
        // WHY: caller может передать общий Options (ColumnDimensionModule делит один инстанс на весь прогон) — dispose только своего.
        bool ownsOptions = geometryOptions is null;
        Options options = geometryOptions ?? new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        try
        {
            GeometryElement? geometry = wall.get_Geometry(options);

            if (geometry is null)
            {
                return references;
            }

            // WHY: дедуп компланарных граней — split-грани стены дают несколько ссылок на одну плоскость.
            var planes = new List<(XYZ Origin, XYZ Normal)>();

            foreach (GeometryObject geometryObject in geometry)
            {
                if (geometryObject is not Solid solid || solid.Volume <= 0)
                {
                    continue;
                }

                foreach (Face face in solid.Faces)
                {
                    if (face is not PlanarFace planarFace || !VectorHelper.IsParallel(planarFace.FaceNormal, normal) || planarFace.Reference is null)
                    {
                        continue;
                    }

                    if (!IsOnClipLine(clipTo, planarFace.Origin))
                    {
                        continue;
                    }

                    if (IsCoplanarAdded(planes, planarFace))
                    {
                        continue;
                    }

                    planes.Add((planarFace.Origin, planarFace.FaceNormal));
                    references.Append(planarFace.Reference);
                }
            }

            return references;
        }
        finally
        {
            if (ownsOptions)
            {
                options.Dispose();
            }
        }
    }

    /// <summary>Возвращает пару ссылок на противоположные фасадные грани стены (для образмеривания толщины).</summary>
    public static ReferenceArray GetWallThicknessFaceReferences(Wall wall, XYZ wallAxis)
    {
        var references = new ReferenceArray();
        if (wall is null)
        {
            return references;
        }

        // WHY: при нулевой оси ось берётся из LocationCurve; только Line, дуговые/скруглённые стены дают пустой результат.
        XYZ axis = wallAxis.IsZeroLength()
            ? (wall.Location as LocationCurve)?.Curve is Line locationLine ? locationLine.Direction : XYZ.Zero
            : wallAxis.Normalize();
        if (axis.IsZeroLength())
        {
            return references;
        }

        // WHY: у вертикальной оси CrossProduct даёт нулевой вектор, а Normalize на нём бросает исключение.
        XYZ cross = XYZ.BasisZ.CrossProduct(axis);
        if (cross.IsZeroLength())
        {
            return references;
        }

        XYZ perp = cross.Normalize();
        XYZ opposite = perp.Negate();

        using Options options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        GeometryElement? geometry = wall.get_Geometry(options);
        if (geometry is null)
        {
            return references;
        }

        // WHY: крайние фасадные грани вместо «первой встреченной» — в многослойной стене первая грань может быть гранью внутреннего слоя.
        PlanarFace? plusFace = null;
        PlanarFace? minusFace = null;
        double plusAlong = double.MinValue;
        double minusAlong = double.MinValue;

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Volume <= 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is not PlanarFace planarFace || planarFace.Reference is null)
                {
                    continue;
                }

                if (!IsMatchingNormal(planarFace.FaceNormal, perp))
                {
                    continue;
                }

                bool isPlus = planarFace.FaceNormal.DotProduct(opposite) < 0;
                double along = planarFace.Origin.DotProduct(isPlus ? perp : opposite);
                if (isPlus)
                {
                    if (IsOutermostBetter(planarFace, plusFace, along, plusAlong))
                    {
                        plusFace = planarFace;
                        plusAlong = along;
                    }
                }
                else if (IsOutermostBetter(planarFace, minusFace, along, minusAlong))
                {
                    minusFace = planarFace;
                    minusAlong = along;
                }
            }
        }

        if (plusFace?.Reference is not null)
        {
            references.Append(plusFace.Reference);
        }

        if (minusFace?.Reference is not null)
        {
            references.Append(minusFace.Reference);
        }

        return references;
    }

    /// <summary>Возвращает упорядоченный массив ссылок на секущие рёбра стены (торцы и проёмы) вдоль линии стены на виде.</summary>
    // WHY: публичный контракт RevitUtils (ReferenceArray) — frozen zone; логика сбора в GetWallCutEdgeWitnesses.
    public static ReferenceArray GetWallCutEdgeReferences(Wall wall, View view, Line clipTo, XYZ? alongDirection = null)
    {
        var references = new ReferenceArray();
        foreach ((Reference reference, XYZ _) in GetWallCutEdgeWitnesses(wall, view, clipTo, alongDirection))
        {
            references.Append(reference);
        }

        return references;
    }

    /// <summary>Секущие рёбра стены с серединой ребра — для проекции along размерной линии.</summary>
    public static IReadOnlyList<(Reference Reference, XYZ Midpoint)> GetWallCutEdgeWitnesses(Wall wall, View view, Line clipTo, XYZ? alongDirection = null)
    {
        if (wall is null || view is null)
        {
            return [];
        }

        // WHY: дуговые стены (не Line) не имеют единой оси — пустой результат вместо мусорного fallback BasisX.
        if (!TryResolveWallLine(wall, alongDirection, out XYZ wallAlong, out XYZ origin))
        {
            return [];
        }

        // WHY: у вертикальной оси CrossProduct даёт нулевой вектор, а Normalize на нём бросает исключение.
        XYZ cross = XYZ.BasisZ.CrossProduct(wallAlong);
        if (cross.IsZeroLength())
        {
            return [];
        }

        XYZ wallPerp = cross.Normalize();

        using Options options = new() { View = view, ComputeReferences = true };
        GeometryElement? geometry = wall.get_Geometry(options);
        if (geometry is null)
        {
            return [];
        }

        var candidates = new List<(double Along, Reference Reference, XYZ Mid)>();

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Volume <= 0)
            {
                continue;
            }

            foreach (Edge edge in solid.Edges)
            {
                if (edge.Reference is null || edge.Reference.ElementReferenceType != ElementReferenceType.REFERENCE_TYPE_CUT_EDGE)
                {
                    continue;
                }

                Curve curve = edge.AsCurve();
                if (curve is not Line edgeLine || !VectorHelper.IsParallel(edgeLine.Direction, wallPerp))
                {
                    continue;
                }

                XYZ mid = curve.Evaluate(0.5, true);
                if (!IsOnClipLine(clipTo, mid))
                {
                    continue;
                }

                double along = (mid - origin).DotProduct(wallAlong);
                candidates.Add((along, edge.Reference, mid));
            }
        }

        candidates.Sort((left, right) => left.Along.CompareTo(right.Along));
        double minDistanceFt = UnitManager.MmToFoot(1.0);
        double lastAlong = double.MinValue;
        var witnesses = new List<(Reference Reference, XYZ Midpoint)>();

        foreach ((double along, Reference reference, XYZ mid) in candidates)
        {
            if (along - lastAlong > minDistanceFt)
            {
                witnesses.Add((reference, mid));
                lastAlong = along;
            }
        }

        return witnesses;
    }

    /// <summary>Возвращает геометрическую ссылку на линию координационной оси (Grid).</summary>
    public static Reference? GetGridReference(Grid grid, Options? geometryOptions = null)
    {
        // WHY: caller может передать общий Options (ColumnDimensionModule делит один инстанс на весь прогон) — dispose только своего.
        bool ownsOptions = geometryOptions is null;
        Options options = geometryOptions ?? new Options { ComputeReferences = true };
        try
        {
            GeometryElement? geometry = grid.get_Geometry(options);
            if (geometry is null)
            {
                return null;
            }

            foreach (GeometryObject geometryObject in geometry)
            {
                if (geometryObject is Line line && line.Reference is not null)
                {
                    return line.Reference;
                }
            }

            return null;
        }
        finally
        {
            if (ownsOptions)
            {
                options.Dispose();
            }
        }
    }

    /// <summary>Находит первую координационную ось, пересекающую отрезок и параллельную parallelDirection.</summary>
    public static Grid? TryFindIntersectingGrid(IEnumerable<Grid> grids, Line line, XYZ? parallelDirection = null)
    {
        foreach (Grid grid in grids)
        {
            if (grid.Curve is not Line gridLine)
            {
                continue;
            }

            if (parallelDirection is not null)
            {
                XYZ target = parallelDirection.Normalize();
                if (!VectorHelper.IsParallel(gridLine.Direction, target))
                {
                    continue;
                }
            }

            if (Intersects(grid.Curve, line))
            {
                return grid;
            }
        }

        return null;
    }

    /// <summary>Проверяет геометрическое пересечение двух кривых (кросс-версионная поддержка Revit 2019-2026).</summary>
    public static bool Intersects(Curve first, Curve second)
    {
#if REVIT2026
        using CurveIntersectResult result = first.Intersect(second, CurveIntersectResultOption.Simple);
        return result.Result == SetComparisonResult.Overlap;
#elif REVIT2025
        IntersectionResultArray? results = null;
        try
        {
            return first.Intersect(second, out results) == SetComparisonResult.Overlap;
        }
        finally
        {
            results?.Dispose();
        }
#else
        return first.Intersect(second) == SetComparisonResult.Overlap;
#endif
    }

    /// <summary>Возвращает все типы линейных размеров документа.</summary>
    public static List<DimensionType> GetLinearDimensionTypes(Document doc)
        => new FilteredElementCollector(doc)
            .OfClass(typeof(DimensionType))
            .Cast<DimensionType>()
            .Where(type => type.StyleType == DimensionStyleType.Linear)
            .ToList();

    /// <summary>Возвращает первый или стандартный тип линейного размера документа.</summary>
    public static DimensionType? GetDefaultLinearDimensionType(Document doc)
        => GetLinearDimensionTypes(doc).FirstOrDefault();

    private static Dimension CreateAndMoveDimension(Document doc, View view, Line line, ReferenceArray references, DimensionType? dimensionType, XYZ? offset)
    {
        Dimension dimension = dimensionType is not null
            ? doc.Create.NewDimension(view, line, references, dimensionType)
            : doc.Create.NewDimension(view, line, references);

        if (offset is not null && !offset.IsZeroLength())
        {
            ElementTransformUtils.MoveElement(doc, dimension.Id, offset);
        }

        return dimension;
    }

    // WHY: резолв направления и точки отсчёта стены: переданное направление либо LocationCurve-Line.
    // Дуговая стена (не Line) направления не имеет — false, а не мусорный fallback BasisX.
    private static bool TryResolveWallLine(Wall wall, XYZ? alongDirection, out XYZ direction, out XYZ origin)
    {
        origin = XYZ.Zero;

        if (alongDirection is not null && !alongDirection.IsZeroLength())
        {
            direction = alongDirection.Normalize();
            return true;
        }

        if ((wall.Location as LocationCurve)?.Curve is not Line locationLine)
        {
            direction = XYZ.Zero;
            return false;
        }

        direction = locationLine.Direction.Normalize();
        origin = locationLine.GetEndPoint(0);
        return true;
    }

    // Along-проекция на clipTo (XY плана: Direction.Z ≈ 0). Unbound — без отсева.
    private static bool IsOnClipLine(Line clipTo, XYZ point)
    {
        if (!clipTo.IsBound)
        {
            return true;
        }

        double along = (point - clipTo.GetEndPoint(0)).DotProduct(clipTo.Direction);
        return along >= -Epsilon && along <= clipTo.Length + Epsilon;
    }

    // WHY: frozen zone (RevitUtils/AGENTS.md) — метод сохранён, сбор граней переехал в CollectOutermostFaces.
    private static void CollectSymbolFaces(GeometryElement symbolGeometry, Transform transform, XYZ direction, List<Face> result)
        => CollectOutermostFaces(symbolGeometry, transform, direction, result);

    // WHY: frozen zone (RevitUtils/AGENTS.md) — метод сохранён, сбор граней переехал в CollectOutermostFaces.
    private static void CollectInstanceFaces(GeometryElement geometry, XYZ direction, List<Face> result)
        => CollectOutermostFaces(geometry, null, direction, result);

    // WHY: крайние грани каждой стороны вместо «первой встреченной» — split-грани и составные семейства
    // колонн дают лишние ссылки, а размер цепляется за внутреннюю грань.
    private static void CollectOutermostFaces(GeometryElement geometry, Transform? transform, XYZ direction, List<Face> result)
    {
        XYZ opposite = direction.Negate();
        PlanarFace? plusFace = null;
        PlanarFace? minusFace = null;
        double plusAlong = double.MinValue;
        double minusAlong = double.MinValue;

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Faces.Size == 0 || solid.Edges.Size == 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is not PlanarFace planarFace)
                {
                    continue;
                }

                XYZ normal = transform is null ? planarFace.FaceNormal : transform.OfVector(planarFace.FaceNormal);
                if (!IsMatchingNormal(normal, direction))
                {
                    continue;
                }

                XYZ origin = transform is null ? planarFace.Origin : transform.OfPoint(planarFace.Origin);
                bool isPlus = normal.DotProduct(opposite) < 0;
                double along = origin.DotProduct(isPlus ? direction : opposite);
                if (isPlus)
                {
                    if (IsOutermostBetter(planarFace, plusFace, along, plusAlong))
                    {
                        plusFace = planarFace;
                        plusAlong = along;
                    }
                }
                else if (IsOutermostBetter(planarFace, minusFace, along, minusAlong))
                {
                    minusFace = planarFace;
                    minusAlong = along;
                }
            }
        }

        if (plusFace is not null)
        {
            result.Add(plusFace);
        }

        if (minusFace is not null)
        {
            result.Add(minusFace);
        }
    }

    // WHY: замена лучшей грани только при строгом улучшении; в пределах Epsilon (компланарные split-грани)
    // приоритет у грани со ссылкой — без Reference размер создать нельзя.
    private static bool IsOutermostBetter(PlanarFace candidate, PlanarFace? current, double candidateAlong, double currentAlong)
    {
        if (current is null)
        {
            return true;
        }

        double delta = candidateAlong - currentAlong;
        return delta > Epsilon || (Math.Abs(delta) <= Epsilon && candidate.Reference is not null && current.Reference is null);
    }

    // WHY: split-грани стены лежат на одной плоскости — расстояние проекции origin на нормаль плоскости меньше Epsilon.
    private static bool IsCoplanarAdded(List<(XYZ Origin, XYZ Normal)> planes, PlanarFace face)
    {
        foreach ((XYZ origin, XYZ normal) in planes)
        {
            if (Math.Abs((face.Origin - origin).DotProduct(normal)) < Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    // WHY: frozen zone — метод нельзя удалить; параллельность — VectorHelper.IsParallel (CrossProduct.IsAlmostEqualTo).
    private static bool IsMatchingNormal(XYZ normal, XYZ direction)
        => VectorHelper.IsParallel(normal, direction);
}
