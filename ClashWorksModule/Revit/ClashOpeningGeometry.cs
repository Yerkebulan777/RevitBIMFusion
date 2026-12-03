using Autodesk.Revit.DB;
using ClashWorksModule.Core;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningElement(Element Element, RevitLinkInstance? Link = null, Transform? ToProject = null)
{
    public string Key => Link is null ? Element.UniqueId : $"{Link.UniqueId}/{Element.UniqueId}";
}

internal sealed class ClashOpeningException : InvalidOperationException
{
    public ClashOpeningException()
    {
    }

    public ClashOpeningException(string message) : base(message)
    {
    }

    public ClashOpeningException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

internal static class ClashOpeningGeometry
{
    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private const double MinimumIntersectionVolume = 1e-9;

    public static Transform CreateFrame(ClashOpeningElement host, ClashOpeningElement source)
    {
        XYZ normal = XYZ.BasisZ;
        XYZ width = XYZ.BasisX;
        if (host.Element is Wall wall)
        {
            if (wall.Location is not LocationCurve { Curve: Line })
            {
                throw new ClashOpeningException("Для задания нужна прямая вертикальная стена.");
            }

            XYZ exterior = host.ToProject?.OfVector(wall.Orientation) ?? wall.Orientation;
            exterior = exterior.Normalize();
            if (Math.Abs(exterior.Z) > Tolerance)
            {
                throw new ClashOpeningException("Для задания нужна вертикальная стена.");
            }
            normal = new XYZ(exterior.X, exterior.Y, 0).Normalize();
            width = XYZ.BasisZ.CrossProduct(normal);
        }
        else if (source.Element is FamilyInstance family)
        {
            XYZ hand = source.ToProject?.OfVector(family.HandOrientation) ?? family.HandOrientation;
            var horizontal = new XYZ(hand.X, hand.Y, 0);
            if (horizontal.GetLength() > Tolerance)
            {
                width = horizontal.Normalize();
            }
        }

        Transform frame = Transform.Identity;
        frame.BasisX = width;
        frame.BasisY = normal.CrossProduct(width);
        frame.BasisZ = normal;
        return frame;
    }

    public static (double Min, double Max) MeasureHostDepth(ClashOpeningElement host, Transform frame)
    {
        var hostObject = (HostObject)host.Element;
        IList<Reference> firstSide;
        IList<Reference> secondSide;
        if (hostObject is Wall)
        {
            firstSide = HostObjectUtils.GetSideFaces(hostObject, ShellLayerType.Exterior);
            secondSide = HostObjectUtils.GetSideFaces(hostObject, ShellLayerType.Interior);
        }
        else
        {
            firstSide = HostObjectUtils.GetTopFaces(hostObject);
            secondSide = HostObjectUtils.GetBottomFaces(hostObject);
        }

        double first = ReadFaceDepth(hostObject, firstSide, host.ToProject, frame.BasisZ);
        double second = ReadFaceDepth(hostObject, secondSide, host.ToProject, frame.BasisZ);
        if (Math.Abs(first - second) <= Tolerance)
        {
            throw new ClashOpeningException("Не удалось определить толщину конструкции.");
        }
        return (Math.Min(first, second), Math.Max(first, second));
    }

    public static Box3D MeasureSource(ClashOpeningElement source, ClashOpeningElement host, Transform frame, (double Min, double Max) depth)
    {
        using ExtractedElementGeometry sourceGeometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(source.Element, source.ToProject);
        using ExtractedElementGeometry hostGeometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(host.Element, host.ToProject);
        RequireSolids(sourceGeometry);
        RequireSolids(hostGeometry);
        (List<Solid> intersections, _) = ClashGeometryExtractor.TryComputeSolidIntersections(sourceGeometry.Solids, hostGeometry.Solids);
        try
        {
            if (!intersections.Any(solid => Math.Abs(solid.Volume) > MinimumIntersectionVolume))
            {
                throw new ClashOpeningException("В текущей модели не найдено объёмное пересечение инженерного элемента и конструкции.");
            }
        }
        finally
        {
            foreach (Solid intersection in intersections)
            {
                intersection.Dispose();
            }
        }

        using Transform toOpening = frame.Inverse;
        using Plane lower = Plane.CreateByNormalAndOrigin(frame.BasisZ, frame.BasisZ * depth.Min);
        using Plane upper = Plane.CreateByNormalAndOrigin(-frame.BasisZ, frame.BasisZ * depth.Max);
        // Use the full body for fittings. For a run, keep its full section between the host faces.
        IEnumerable<Solid> solids = source.Element is MEPCurve
            ? ClipToHost(sourceGeometry.Solids, lower, upper)
            : sourceGeometry.Solids;
        Box3D? bounds = ClashGeometryBounds.MeasureSolids(solids, toOpening, MinimumIntersectionVolume);

        return bounds is { } result && result.MaxX - result.MinX > Tolerance && result.MaxY - result.MinY > Tolerance
            ? result
            : throw new ClashOpeningException("Не удалось измерить объёмный габарит инженерного элемента.");
    }

    public static Box3D? MeasureTask(FamilyInstance task, Transform toOpening)
    {
        using ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(task);
        return ClashGeometryBounds.MeasureSolids(geometry.Solids, toOpening);
    }

    private static double ReadFaceDepth(HostObject host, IList<Reference> faces, Transform? toProject, XYZ normal)
    {
        double? depth = null;
        foreach (Reference reference in faces)
        {
            if (host.GetGeometryObjectFromReference(reference) is not PlanarFace face)
            {
                depth = null;
                break;
            }

            using (face)
            {
                XYZ faceNormal = toProject?.OfVector(face.FaceNormal) ?? face.FaceNormal;
                XYZ origin = toProject?.OfPoint(face.Origin) ?? face.Origin;
                double distance = normal.DotProduct(origin);
                if (faceNormal.Normalize().CrossProduct(normal).GetLength() > Tolerance
                    || depth is { } previous && Math.Abs(previous - distance) > Tolerance)
                {
                    depth = null;
                    break;
                }
                depth = distance;
            }
        }
        return depth ?? throw new ClashOpeningException("Для задания нужны две плоские параллельные грани стены или горизонтального перекрытия.");
    }

    private static void RequireSolids(ExtractedElementGeometry geometry)
    {
        if (geometry.Solids.Count == 0 || geometry.Meshes.Count > 0
            || geometry.Solids.Any(solid => !(Math.Abs(solid.Volume) > 0)))
        {
            throw new ClashOpeningException("Для расчёта задания нужны замкнутые объёмные тела обоих элементов.");
        }
    }

    private static IEnumerable<Solid> ClipToHost(IEnumerable<Solid> solids, Plane lower, Plane upper)
    {
        foreach (Solid solid in solids)
        {
            using Solid above = BooleanOperationsUtils.CutWithHalfSpace(solid, lower);
            if (above.Faces.Size == 0)
            {
                continue;
            }

            using Solid clipped = BooleanOperationsUtils.CutWithHalfSpace(above, upper);
            yield return clipped;
        }
    }
}
