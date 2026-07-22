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
    public static bool TryDrawDebugChainLine(Document doc, View view, IList<Element> elements, XYZ wallAxis, ILogger? logger = null)
    {
        if (!TryComputeChainLine(view, elements, wallAxis, logger, out Line dimLine, out int faceCount))
        {
            return false;
        }

        _ = doc.Create.NewDetailCurve(view, dimLine);
        logger?.LogInformation(
            "Drew debug chain line: {Count} faces, length {Length:F2} ft",
            faceCount,
            dimLine.Length);

        return true;
    }

    public static bool TryCreateChain(Document doc, View view, IList<Element> elements, XYZ wallAxis, ILogger? logger = null)
    {
        if (!TryComputeChainLine(view, elements, wallAxis, logger, out Line dimLine, out int faceCount))
        {
            return false;
        }

        // Revit требует ReferenceArray (не IList<Reference>) для API создания размера.
        ReferenceArray references = new();
        CollectChainReferences(elements, wallAxis, references);

        _ = doc.Create.NewDimension(view, dimLine, references);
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
        ILogger? logger,
        out Line dimLine,
        out int faceCount)
    {
        dimLine = null!;
        faceCount = 0;

        List<(Reference Reference, double Projection)> entries = [];
        XYZ outwardAxis = XYZ.BasisZ.CrossProduct(wallAxis);
        double offset = UnitManager.MmToFoot(OffsetMm);
        double outwardSign = 0;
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
                    if (outwardSign == 0)
                    {
                        outwardSign = wall.Orientation.DotProduct(outwardAxis) >= 0 ? 1.0 : -1.0;
                        logger?.LogDebug("Outward sign resolved to {Sign} from first wall {Id}", outwardSign, wall.Id);
                    }

                    XYZ mid = line.Evaluate(0.5, true);
                    XYZ exteriorAxis = mid + (wall.Orientation * (wall.Width / 2.0));
                    exteriorAxisPoints.Add(exteriorAxis);

                    XYZ start = line.GetEndPoint(0);
                    XYZ end = line.GetEndPoint(1);
                    double startProj = start.DotProduct(wallAxis);
                    double endProj = end.DotProduct(wallAxis);
                    alongMin = Math.Min(alongMin, Math.Min(startProj, endProj));
                    alongMax = Math.Max(alongMax, Math.Max(startProj, endProj));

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
            "Chain along [{X:F2},{Y:F2}]: {Entries} faces, skipped {Skipped} walls without exterior face",
            wallAxis.X, wallAxis.Y, entries.Count, skippedNoFace);

        if (!TryBuildChainLine(view, wallAxis, outwardAxis, outwardSign, offset, entries, exteriorAxisPoints, alongMin, alongMax, out dimLine))
        {
            return false;
        }

        faceCount = entries.Count;
        return true;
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
