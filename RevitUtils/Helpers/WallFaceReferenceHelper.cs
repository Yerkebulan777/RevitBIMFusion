using Autodesk.Revit.DB;
using GeometryUtils;

namespace RevitUtils.Helpers;

/// <summary>
/// Выбор ссылок на грани стен по геометрии solid (Building Coder — iterate faces + ComputeReferences).
/// </summary>
public static class WallFaceReferenceHelper
{
    // Запас за внутренней гранью стены при пробе наружной грани (100 мм в футах).
    private const double BehindWallMarginFt = 100.0 / 304.8;

    /// <summary>
    /// Планарная грань, параллельная targetNormal, ближайшая к probePoint.
    /// </summary>
    public static bool TryGetClosestParallelFace(
        Element element,
        XYZ probePoint,
        XYZ targetNormal,
        out Reference reference,
        out XYZ faceCenter)
    {
        reference = null!;
        faceCenter = XYZ.Zero;

        if (targetNormal.IsZeroLength())
        {
            return false;
        }

        XYZ normal = targetNormal.Normalize();
        using Options options = new()
        {
            ComputeReferences = true,
            DetailLevel = ViewDetailLevel.Fine,
        };

        GeometryElement? geometry = element.get_Geometry(options);

        if (geometry is null)
        {
            return false;
        }

        double bestDistance = double.MaxValue;
        PlanarFace? bestFace = null;

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Volume <= 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is not PlanarFace planarFace)
                {
                    continue;
                }

                if (!VectorHelper.IsParallel(planarFace.FaceNormal, normal))
                {
                    continue;
                }

                XYZ vector = probePoint - planarFace.Origin;
                double distance = vector.DotProduct(-planarFace.FaceNormal);

                if (distance >= 0 && distance < bestDistance)
                {
                    bestDistance = distance;
                    bestFace = planarFace;
                }
            }
        }

        if (bestFace?.Reference is null)
        {
            return false;
        }

        reference = bestFace.Reference;
        faceCenter = EvaluateFaceCenter(bestFace);
        return true;
    }


    /// <summary>Фасадная грань стены по известному направлению «наружу», без центроида.</summary>
    public static bool TryGetFacadeFaceByOutwardAxis(
        Wall wall,
        XYZ outwardAxis,
        out Reference reference,
        out XYZ faceCenter)
    {
        reference = null!;
        faceCenter = XYZ.Zero;

        if (outwardAxis.IsZeroLength() || wall.Location is not LocationCurve locationCurve)
        {
            return false;
        }

        XYZ outward = outwardAxis.Normalize();

        // Проба ставится ЗА внутренней гранью (смещение на толщину стены + запас), поэтому
        // условие distance >= 0 в TryGetClosestParallelFace отсекает внутреннюю грань и оставляет
        // только наружную — при любой привязке линии расположения (Core/Finish Face, не центр).
        // TryGetOutwardFacadeFace для этого не годится: там сторону выбирает центроид здания,
        // и на невыпуклом плане он возвращает внутреннюю грань.
        double reach = Math.Max(wall.Width, 0) + BehindWallMarginFt;
        XYZ probe = locationCurve.Curve.Evaluate(0.5, true) - (outward * reach);

        return TryGetClosestParallelFace(wall, probe, outward, out reference, out faceCenter);
    }


    /// <summary>Наружная фасадная грань стены: параллельна перпендикуляру оси, дальше от центроида здания.</summary>
    public static bool TryGetOutwardFacadeFace(
        Wall wall,
        XYZ wallAxis,
        XYZ buildingCentroid,
        out Reference reference,
        out XYZ faceCenter)
    {
        reference = null!;
        faceCenter = XYZ.Zero;

        XYZ perpendicular = XYZ.BasisZ.CrossProduct(wallAxis);

        if (perpendicular.IsZeroLength())
        {
            return false;
        }

        perpendicular = perpendicular.Normalize();
        XYZ opposite = perpendicular.Negate();

        bool hasPlus = TryGetClosestParallelFace(wall, buildingCentroid, perpendicular, out Reference plusRef, out XYZ plusCenter);
        bool hasMinus = TryGetClosestParallelFace(wall, buildingCentroid, opposite, out Reference minusRef, out XYZ minusCenter);

        if (!hasPlus && !hasMinus)
        {
            return false;
        }

        if (!hasMinus || (hasPlus && ScoreOutward(plusCenter, buildingCentroid, perpendicular) >=
                ScoreOutward(minusCenter, buildingCentroid, perpendicular)))
        {
            reference = plusRef;
            faceCenter = plusCenter;
            return true;
        }

        reference = minusRef;
        faceCenter = minusCenter;
        return true;
    }


    /// <summary>
    /// Interior-грань стены для room-dimension: фасадная грань, ближайшая к центроиду помещения.
    /// </summary>
    public static bool TryGetInteriorFacadeFace(
        Wall wall,
        XYZ wallAxis,
        XYZ roomCentroid,
        out Reference reference,
        out XYZ faceCenter)
    {
        reference = null!;
        faceCenter = XYZ.Zero;

        XYZ perpendicular = XYZ.BasisZ.CrossProduct(wallAxis);

        if (perpendicular.IsZeroLength())
        {
            return false;
        }

        perpendicular = perpendicular.Normalize();
        XYZ opposite = perpendicular.Negate();

        bool hasPlus = TryGetClosestParallelFace(wall, roomCentroid, perpendicular, out Reference plusRef, out XYZ plusCenter);
        bool hasMinus = TryGetClosestParallelFace(wall, roomCentroid, opposite, out Reference minusRef, out XYZ minusCenter);

        if (!hasPlus && !hasMinus)
        {
            return false;
        }

        if (!hasMinus || (hasPlus && plusCenter.DistanceTo(roomCentroid) <= minusCenter.DistanceTo(roomCentroid)))
        {
            reference = plusRef;
            faceCenter = plusCenter;
            return true;
        }

        reference = minusRef;
        faceCenter = minusCenter;
        return true;
    }


    private static double ScoreOutward(XYZ faceCenter, XYZ buildingCentroid, XYZ outwardAxis) =>
        (faceCenter - buildingCentroid).DotProduct(outwardAxis);


    private static XYZ EvaluateFaceCenter(PlanarFace face)
    {
        BoundingBoxUV bbox = face.GetBoundingBox();
        UV mid = new((bbox.Min.U + bbox.Max.U) * 0.5, (bbox.Min.V + bbox.Max.V) * 0.5);
        return face.Evaluate(mid);
    }
}
