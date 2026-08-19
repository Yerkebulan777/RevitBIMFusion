using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Services;

/// <summary>Геометрия колонны: грани по направлению и габариты профиля из swept profile.</summary>
internal static class ColumnGeometryService
{
    /// <summary>Возвращает грани колонны, нормаль которых параллельна заданной оси.
    /// direction 0 — грани вдоль HandOrientation, direction 1 — грани вдоль FacingOrientation.</summary>
    public static List<Face> GetFacesByDirection(Options options, FamilyInstance column, int direction)
    {
        var result = new List<Face>();
        GeometryElement geometry = column.get_Geometry(options);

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
                foreach (GeometryObject symbolObject in symbolGeometry)
                {
                    if (symbolObject is not Solid solid || solid.Faces.Size == 0 || solid.Edges.Size == 0)
                    {
                        continue;
                    }

                    foreach (Face face in solid.Faces)
                    {
                        UV center = new(0.5, 0.5);
                        XYZ normal = transform.OfVector(face.ComputeNormal(center));
                        if (IsTargetNormal(normal, column, direction))
                        {
                            result.Add(face);
                        }
                    }
                }
            }
            else
            {
                foreach (GeometryObject elementObject in geometry)
                {
                    if (elementObject is not Solid solid || solid.Faces.Size == 0 || solid.Edges.Size == 0)
                    {
                        continue;
                    }

                    foreach (Face face in solid.Faces)
                    {
                        UV center = new(0.5, 0.5);
                        XYZ normal = face.ComputeNormal(center);
                        if (!IsTargetNormal(normal, column, direction))
                        {
                            continue;
                        }

                        bool alreadyAdded = result.Any(existing => existing.ComputeNormal(center).IsAlmostEqualTo(normal));
                        if (!alreadyAdded)
                        {
                            result.Add(face);
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Габариты сечения колонны из swept profile: (вдоль X семейства, вдоль Y семейства) в футах.</summary>
    public static (double SizeX, double SizeY) GetProfileSize(FamilyInstance column)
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

            if (line.Direction.IsAlmostEqualTo(XYZ.BasisX))
            {
                sizeX = line.Length;
            }
            else if (line.Direction.IsAlmostEqualTo(XYZ.BasisY))
            {
                sizeY = line.Length;
            }
        }

        return (sizeX, sizeY);
    }

    private static bool IsTargetNormal(XYZ normal, FamilyInstance column, int direction)
        => direction == 0
            ? normal.IsAlmostEqualTo(column.HandOrientation) || normal.IsAlmostEqualTo(column.HandOrientation.Negate())
            : normal.IsAlmostEqualTo(column.FacingOrientation) || normal.IsAlmostEqualTo(column.FacingOrientation.Negate());
}
