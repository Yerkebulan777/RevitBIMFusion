using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит цепочку размеров по наружным граням коллинеарной группы стен: линия размера
/// параллельна стенам, вынесена наружу здания на фиксированный отступ.</summary>
public static class DimensionService
{
    private const double OffsetMm = 1000.0;

    /// <summary>Отладочная замена цепочки размера: линия детализации на рассчитанной позиции цепочки.</summary>
    public static bool TryDrawDebugChainLine(
        Document doc,
        View view,
        IList<Element> elements,
        XYZ wallAxis,
        XYZ buildingCentroid,
        ILogger? logger,
        out string? errorMessage)
    {
        errorMessage = null;

        if (!TryComputeChainLine(view, elements, wallAxis, buildingCentroid, logger, out Line dimLine, out int faceCount))
        {
            errorMessage = "Не удалось рассчитать линию размерной цепочки (недостаточно опорных граней).";
            return false;
        }

        try
        {
            _ = doc.Create.NewDetailCurve(view, dimLine);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            errorMessage = ex.Message;
            logger?.LogError(ex, "Revit API failed to create debug chain line");
            return false;
        }

        logger?.LogInformation(
            "Drew debug chain line: {Count} faces, length {Length:F2} ft",
            faceCount,
            dimLine.Length);

        return true;
    }

    public static bool TryCreateChain(
        Document doc,
        View view,
        IList<Element> elements,
        XYZ wallAxis,
        XYZ buildingCentroid,
        ILogger? logger,
        out string? errorMessage)
    {
        errorMessage = null;

        if (!TryComputeChainLine(view, elements, wallAxis, buildingCentroid, logger, out Line dimLine, out int faceCount))
        {
            errorMessage = "Не удалось рассчитать линию размерной цепочки (недостаточно опорных граней).";
            return false;
        }

        // Revit требует ReferenceArray (не IList<Reference>) для API создания размера.
        ReferenceArray references = new();
        CollectChainReferences(elements, wallAxis, references);

        try
        {
            _ = doc.Create.NewDimension(view, dimLine, references);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            errorMessage = ex.Message;
            logger?.LogError(ex, "Revit API failed to create dimension chain");
            return false;
        }

        logger?.LogInformation(
            "Created dimension chain: {Count} faces, length {Length:F2} ft",
            faceCount,
            dimLine.Length);

        return true;
    }

    private static void CollectChainReferences(IList<Element> elements, XYZ wallAxis, ReferenceArray references)
    {
        List<(Reference Reference, double Projection)> entries = [];

        foreach (Element element in elements)
        {
            if (element is Wall wall && wall.Location is LocationCurve locationCurve && locationCurve.Curve is Line line)
            {
                XYZ direction = line.Direction.Normalize();

                if (!VectorHelper.IsParallel(direction, wallAxis))
                {
                    continue;
                }

                IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

                if (faces.Count == 0)
                {
                    continue;
                }

                XYZ start = line.GetEndPoint(0);
                XYZ end = line.GetEndPoint(1);
                double orderProj = Math.Min(start.DotProduct(wallAxis), end.DotProduct(wallAxis));
                entries.Add((faces[0], orderProj));
            }
        }

        foreach ((Reference reference, _) in entries.OrderBy(e => e.Projection))
        {
            references.Append(reference);
        }
    }

    private static bool TryComputeChainLine(
        View view,
        IList<Element> elements,
        XYZ wallAxis,
        XYZ buildingCentroid,
        ILogger? logger,
        out Line dimLine,
        out int faceCount)
    {
        dimLine = null!;
        faceCount = 0;

        List<(Reference Reference, double Projection)> entries = [];
        XYZ outwardAxis = XYZ.BasisZ.CrossProduct(wallAxis);
        if (outwardAxis.IsZeroLength())
        {
            return false;
        }

        outwardAxis = outwardAxis.Normalize();
        double offset = UnitManager.MmToFoot(OffsetMm);
        double outwardSign = ResolveOutwardSign(elements, wallAxis, outwardAxis, buildingCentroid, logger);
        int skippedNoFace = 0;
        List<XYZ> exteriorAxisPoints = [];
        double alongMin = double.MaxValue;
        double alongMax = double.MinValue;

        foreach (Element element in elements)
        {
            if (element is Wall wall && wall.Location is LocationCurve locationCurve && locationCurve.Curve is Line line)
            {
                XYZ direction = line.Direction.Normalize();

                if (VectorHelper.IsParallel(direction, wallAxis))
                {
                    XYZ start = line.GetEndPoint(0);
                    XYZ end = line.GetEndPoint(1);
                    double startProj = start.DotProduct(wallAxis);
                    double endProj = end.DotProduct(wallAxis);
                    alongMin = Math.Min(alongMin, Math.Min(startProj, endProj));
                    alongMax = Math.Max(alongMax, Math.Max(startProj, endProj));

                    if (WallExteriorGeometry.TryGetExteriorFaceCenter(wall, out XYZ faceCenter))
                    {
                        exteriorAxisPoints.Add(faceCenter);
                    }
                    else
                    {
                        XYZ mid = line.Evaluate(0.5, true);
                        exteriorAxisPoints.Add(
                            ResolveExteriorAxisPoint(mid, wall.Width, outwardAxis, outwardSign, buildingCentroid));
                    }

                    IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

                    if (faces.Count > 0)
                    {
                        Reference face = faces[0];
                        double orderProj = Math.Min(startProj, endProj);
                        entries.Add((face, orderProj));
                    }
                    else
                    {
                        skippedNoFace++;
                    }
                }
            }
        }

        logger?.LogDebug(
            "Chain along [{X:F2},{Y:F2}]: {Entries} faces, skipped {Skipped} walls without exterior face, outward sign {Sign}",
            wallAxis.X,
            wallAxis.Y,
            entries.Count,
            skippedNoFace,
            outwardSign);

        if (!TryBuildChainLine(view, wallAxis, outwardAxis, outwardSign, offset, entries, exteriorAxisPoints, alongMin, alongMax, out dimLine))
        {
            return false;
        }

        faceCount = entries.Count;
        return true;
    }

    private static double ResolveOutwardSign(
        IList<Element> elements,
        XYZ wallAxis,
        XYZ outwardAxis,
        XYZ buildingCentroid,
        ILogger? logger)
    {
        double sum = 0;
        int count = 0;

        foreach (Element element in elements)
        {
            if (element is Wall wall && wall.Location is LocationCurve locationCurve && locationCurve.Curve is Line line)
            {
                if (!VectorHelper.IsParallel(line.Direction.Normalize(), wallAxis))
                {
                    continue;
                }

                if (WallExteriorGeometry.TryGetExteriorFaceCenter(wall, out XYZ faceCenter))
                {
                    sum += (faceCenter - buildingCentroid).DotProduct(outwardAxis);
                }
                else
                {
                    XYZ mid = line.Evaluate(0.5, true);
                    sum += (mid - buildingCentroid).DotProduct(outwardAxis);
                }

                count++;
            }
        }

        double sign = count == 0 || sum >= 0 ? 1.0 : -1.0;
        logger?.LogDebug("Outward sign resolved to {Sign} from {Count} wall(s)", sign, count);
        return sign;
    }

    /// <summary>Точка на наружной грани: сторона оси, дальше от центроида здания вдоль outward.</summary>
    private static XYZ ResolveExteriorAxisPoint(
        XYZ mid,
        double wallWidth,
        XYZ outwardAxis,
        double outwardSign,
        XYZ buildingCentroid)
    {
        double halfWidth = wallWidth * 0.5;
        XYZ sidePlus = mid + (outwardAxis * halfWidth);
        XYZ sideMinus = mid - (outwardAxis * halfWidth);
        XYZ outward = outwardAxis * outwardSign;

        double plusScore = (sidePlus - buildingCentroid).DotProduct(outward);
        double minusScore = (sideMinus - buildingCentroid).DotProduct(outward);

        return plusScore >= minusScore ? sidePlus : sideMinus;
    }

    private static bool TryBuildChainLine(
        View view,
        XYZ wallAxis,
        XYZ outwardAxis,
        double outwardSign,
        double offset,
        List<(Reference Reference, double Projection)> entries,
        List<XYZ> exteriorAxisPoints,
        double alongMin,
        double alongMax,
        out Line dimLine)
    {
        dimLine = null!;

        if (entries.Count < 2)
        {
            return false;
        }

        entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));
        double span = alongMax - alongMin;
        double alongMid = (alongMin + alongMax) / 2.0;

        double wallOffsetCoord = exteriorAxisPoints.Count == 0
            ? 0
            : exteriorAxisPoints.Max(p => outwardSign * p.DotProduct(outwardAxis)) / outwardSign;

        XYZ axisPoint = (wallAxis * alongMid) + (outwardAxis * wallOffsetCoord) + (XYZ.BasisZ * view.Origin.Z);
        XYZ basePoint = axisPoint + (outwardAxis * (outwardSign * offset));
        XYZ startPoint = basePoint - (wallAxis * ((span / 2.0) + 1.0));
        XYZ endPoint = basePoint + (wallAxis * ((span / 2.0) + 1.0));
        dimLine = Line.CreateBound(startPoint, endPoint);
        return true;
    }
}
