using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Режим подмены при чтении источника: радиус поиска ближайшей стены.</summary>
internal sealed record WallSubstitution(double RadiusFt);

/// <summary>
/// Подмена ссылки источника ближайшей гранью стены: для не-стен (колонна, семейство, опорная плоскость)
/// и для стен, ссылка на которые не читается. Только для чтения источника.
/// </summary>
internal static class DimensionCopyWallSubstitution
{
    /// <summary>Положение грани в координатах линии: плоскость (Along) и интервал поперёк линии.</summary>
    internal static (double Along, double OffsetMin, double OffsetMax) FaceSpan(CopyLinePlan line, XYZ[] corners)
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
    /// Ссылка на не-стену (колонна, семейство, опорная плоскость) или нечитаемая стена: берётся её грань (или габарит, см. <see cref="SourceCorners"/>)
    /// и ближайшая к ней по линии грань стены, перекрывающая её поперёк (с зазором до радиуса);
    /// стены из <paramref name="excludedWalls"/> (уже указаны в этом размере) пропускаются.
    /// </summary>
    internal static bool TryRead(
        Document doc,
        CopyLinePlan line,
        Element element,
        Reference reference,
        WallSubstitution substitution,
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

        XYZ pad = new(substitution.RadiusFt, substitution.RadiusFt, 0);
        Outline outline = new(low - pad, high + pad);

        var candidates = new List<(Wall Wall, Reference Reference, CopyFacePlan Plan)>();
        foreach (Wall wall in new FilteredElementCollector(doc).OfClass(typeof(Wall)).WherePasses(new BoundingBoxIntersectsFilter(outline)))
        {
            long wallId = ElementIdHelper.GetRaw(wall.Id);
            if (excludedWalls.Contains(wallId))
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
                candidates.Add((wall, sideReference, new CopyFacePlan(wallId, faceAlong, faceMin, faceMax)));
            }
        }

        // Ближайшая грань может оказаться непригодной (стена без оси): берётся следующая по расстоянию.
        foreach (int index in DimensionCopyGeometry.OrderNearestFaces(along, offsetMin, offsetMax, substitution.RadiusFt, [.. candidates.Select(static candidate => candidate.Plan)]))
        {
            if (DimensionCopySourceReader.TryReadWallWitness(doc, line, candidates[index].Wall, candidates[index].Reference, out witness, out host, out _))
            {
                witness = witness with { Substituted = true };
                return true;
            }
        }

        witness = default;
        host = default;
        return false;
    }
}
