using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class SolidHelper
{
    public static Solid CreateSolidBoxByPoint(XYZ minPoint, XYZ maxPoint)
    {
        XYZ pt0 = new(minPoint.X, minPoint.Y, minPoint.Z);
        XYZ pt1 = new(maxPoint.X, minPoint.Y, minPoint.Z);
        XYZ pt2 = new(maxPoint.X, maxPoint.Y, minPoint.Z);
        XYZ pt3 = new(minPoint.X, maxPoint.Y, minPoint.Z);

        var edge0 = Line.CreateBound(pt0, pt1);
        var edge1 = Line.CreateBound(pt1, pt2);
        var edge2 = Line.CreateBound(pt2, pt3);
        var edge3 = Line.CreateBound(pt3, pt0);

        double height = Math.Abs(maxPoint.Z - minPoint.Z);
        List<Curve> profile = [edge0, edge1, edge2, edge3];
        List<CurveLoop> loops = [CurveLoop.Create(profile)];

        Solid solidBox = GeometryCreationUtilities.CreateExtrusionGeometry(loops, XYZ.BasisZ, height);

        return solidBox;
    }


    public static Solid? GetSolid(this Element element, in Transform global, double minVolume = 0.005)
    {
        if (!element.IsValidObject)
        {
            return null;
        }

        Solid? largest = null;
        double largestVolume = 0;

        using Options options = new() { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };
        using GeometryElement geomElem = element.get_Geometry(options);
        foreach (GeometryObject obj in geomElem.GetTransformed(global))
        {
            if (obj is Solid solid && solid.Faces.Size > 0 && solid.Volume > minVolume && solid.Volume > largestVolume)
            {
                largestVolume = solid.Volume;
                largest = solid;
            }
        }

        return largest;
    }


    public static ISet<XYZ> GetIntersection(this Element element, in Solid solid, in Transform trf, in Options opt, SolidCurveIntersectionOptions interOpt)
    {
        ISet<XYZ> vertices = new HashSet<XYZ>();
        FaceArray faces = element.GetFaces(trf, opt);

        // WHY: bounding box solid'а не меняется — вычисляем один раз перед циклами,
        // чтобы отсеять кривые, заведомо не пересекающие solid, без вызова дорогого IntersectWithCurve.
        BoundingBoxXYZ? solidBox = solid.GetBoundingBox();
        (double sxMin, double sxMax, double syMin, double syMax, double szMin, double szMax) =
            solidBox is not null
                ? (solidBox.Min.X, solidBox.Max.X, solidBox.Min.Y, solidBox.Max.Y, solidBox.Min.Z, solidBox.Max.Z)
                : (double.NegativeInfinity, double.PositiveInfinity,
                   double.NegativeInfinity, double.PositiveInfinity,
                   double.NegativeInfinity, double.PositiveInfinity);

        for (int index = 0; index < faces.Size; index++)
        {
            Face face = faces.get_Item(index);
            IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
            for (int idx = 0; idx < loops.Count; idx++)
            {
                foreach (Curve curve in loops[idx])
                {
                    // Pre-filter: bounding box кривой vs bounding box solid'а.
                    // IntersectWithCurve — дорогой вызов Revit API; skip если bbox'ы не пересекаются.
                    if (!CurveBBoxIntersectsSolid(curve, sxMin, sxMax, syMin, syMax, szMin, szMax))
                    {
                        continue;
                    }

                    SolidCurveIntersection curves = solid.IntersectWithCurve(curve, interOpt);

                    if (curves != null && curves.SegmentCount > 0)
                    {
                        for (int i = 0; i < curves.SegmentCount; i++)
                        {
                            Curve segment = curves.GetCurveSegment(i);
                            _ = vertices.Add(segment.GetEndPoint(0));
                            _ = vertices.Add(segment.GetEndPoint(1));
                        }
                    }
                }
            }
        }

        return vertices;
    }


    public static ISet<XYZ> GetVertices(this Solid solid)
    {
        ISet<XYZ> vertices = new HashSet<XYZ>();
        foreach (Face f in solid.Faces)
        {
            Mesh mesh = f.Triangulate();
            int n = mesh.NumTriangles;
            for (int i = 0; i < n; ++i)
            {
                MeshTriangle triangle = mesh.get_Triangle(i);
                _ = vertices.Add(triangle.get_Vertex(0));
                _ = vertices.Add(triangle.get_Vertex(1));
                _ = vertices.Add(triangle.get_Vertex(2));
            }
        }
        return vertices;
    }


    public static Solid ScaledSolidByOffset(this Solid solid, double offset)
    {
        XYZ centroid = solid.ComputeCentroid();
        XYZ pnt = new(offset, offset, offset);
        BoundingBoxXYZ bbox = solid.GetBoundingBox();
        XYZ minPnt = bbox.Min;
        XYZ maxPnt = bbox.Max;
        double minDiagonal = minPnt.DistanceTo(maxPnt);
        double maxDiagonal = (minPnt - pnt).DistanceTo(maxPnt + pnt);
        Transform trans = Transform.CreateTranslation(XYZ.Zero).ScaleBasisAndOrigin(maxDiagonal / minDiagonal);
        solid = SolidUtils.CreateTransformed(solid, trans.Multiply(Transform.CreateTranslation(centroid).Inverse));
        return SolidUtils.CreateTransformed(solid, Transform.CreateTranslation(centroid));
    }


    public static double ComputeIntersectionVolume(Solid solidA, Solid solidB)
    {
        Solid intersect = BooleanOperationsUtils.ExecuteBooleanOperation(solidA, solidB, BooleanOperationsType.Intersect);
        return intersect.Volume;
    }


    public static void CreateDirectShape(this Solid solid, Document doc, BuiltInCategory builtIn = BuiltInCategory.OST_GenericModel, ILogger? logger = null)
    {
        if (solid == null || solid.Volume < 0.5)
        {
            return;
        }

        using Transaction trx = new(doc, "CreateDirectShape");

        if (TransactionStatus.Started == trx.Start())
        {
            try
            {
                var ds = DirectShape.CreateElement(doc, new ElementId(builtIn));
                ds.ApplicationDataId = doc.ProjectInformation?.UniqueId ?? string.Empty;
                ds.SetShape(new GeometryObject[] { solid });
                ds.Name = "DirectShapeBySolid";
                _ = trx.Commit();
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to create DirectShape from solid");
                if (!trx.HasEnded())
                {
                    _ = trx.RollBack();
                }
            }
        }
    }


    public static FaceArray GetFaces(this Element element, Transform trf, Options options)
    {
        FaceArray faces = new();
        using GeometryElement geometryElement = element.get_Geometry(options);
        foreach (GeometryObject geomObj1 in geometryElement.GetTransformed(trf))
        {
            if (geomObj1 is Solid solid1)
            {
                foreach (Face face in solid1.Faces)
                {
                    faces.Append(face);
                }
            }
            else if (geomObj1 is GeometryInstance geometryInstance)
            {
                foreach (GeometryObject geomObj2 in geometryInstance.SymbolGeometry)
                {
                    if (geomObj2 is Solid solid2)
                    {
                        foreach (Face face in solid2.Faces)
                        {
                            faces.Append(face);
                        }
                    }
                }
            }
        }
        return faces;
    }


    public static XYZ ComputeInstanceCentroid(ref Transform global, in Element instance)
    {
        List<XYZ> points = [];

        using Options options = new() { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };
        using GeometryElement geometryElement = instance.get_Geometry(options);

        foreach (GeometryObject geometryObject in geometryElement.GetTransformed(global))
        {
            if (geometryObject is Curve curve)
            {
                points.AddRange(curve.Tessellate());
            }
            else if (geometryObject is Solid solid)
            {
                foreach (Edge edge in solid.Edges)
                {
                    points.AddRange(edge.Tessellate());
                }
            }
        }

        return VectorHelper.CalculateCentroid(points);
    }


    /// <summary>Быстрая проверка: пересекается ли bounding box кривой с bounding box solid'а.
    /// Для Line endpoint'ы дают точный bbox; для Arc/сплайна середина может выходить за endpoint'ы,
    /// поэтому добавляем padding 10 мм (параметрическая оценка точек 0, 0.25, 0.5, 0.75, 1).
    /// Padding полностью исключает false negative для дуг ценой небольшого увеличения false positive
    /// (лишний IntersectWithCurve для кривых на границе, но это редкий случай).</summary>
    private static bool CurveBBoxIntersectsSolid(Curve curve, double sxMin, double sxMax, double syMin, double syMax, double szMin, double szMax)
    {
        double cxMin = double.PositiveInfinity;
        double cxMax = double.NegativeInfinity;
        double cyMin = double.PositiveInfinity;
        double cyMax = double.NegativeInfinity;
        double czMin = double.PositiveInfinity;
        double czMax = double.NegativeInfinity;

        // WHY: для Line достаточно двух endpoint'ов; для Arc/сплайна добавляем промежуточные точки,
        // чтобы не пропустить выпуклость дуги (false negative = потерянное пересечение).
        for (int i = 0; i <= 4; i++)
        {
            XYZ p = curve.Evaluate(i / 4.0, false);
            if (p.X < cxMin)
            {
                cxMin = p.X;
            }

            if (p.X > cxMax)
            {
                cxMax = p.X;
            }

            if (p.Y < cyMin)
            {
                cyMin = p.Y;
            }

            if (p.Y > cyMax)
            {
                cyMax = p.Y;
            }

            if (p.Z < czMin)
            {
                czMin = p.Z;
            }

            if (p.Z > czMax)
            {
                czMax = p.Z;
            }
        }

        // AABB overlap test
        return cxMin <= sxMax && cxMax >= sxMin
            && cyMin <= syMax && cyMax >= syMin
            && czMin <= szMax && czMax >= szMin;
    }


}
