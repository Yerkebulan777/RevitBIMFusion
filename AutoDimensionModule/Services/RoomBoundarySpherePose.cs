namespace AutoDimensionModule.Services;

// Центр шара (XY + Z, Z задаёт caller). Чистая геометрия без Revit API — net8-тесты.
internal static class RoomBoundarySpherePose
{
    public static (double X, double Y, double Z) Center(
        double midX,
        double midY,
        double outwardX,
        double outwardY,
        double levelZ,
        double outwardOffset)
    {
        double length = Math.Sqrt((outwardX * outwardX) + (outwardY * outwardY));
        if (length < 1e-12)
        {
            return (midX, midY, levelZ);
        }

        double scale = outwardOffset / length;
        return (midX + (outwardX * scale), midY + (outwardY * scale), levelZ);
    }
}
