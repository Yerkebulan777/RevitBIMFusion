namespace ClashWorksModule.Core;

internal static class ClashOpeningSizing
{
    public const double Tolerance = 1e-6;

    public static Box3D Size(Box3D required, double levelElevation, double sizeStep, double elevationStep, bool isWall)
    {
        double centerX = (required.MinX + required.MaxX) / 2;
        double centerY = (required.MinY + required.MaxY) / 2;
        double width = RoundUp(required.MaxX - required.MinX, sizeStep);
        double height = RoundUp(required.MaxY - required.MinY, sizeStep);
        double bottom = centerY - height / 2;
        double farFace = required.MaxZ;
        if (elevationStep > 0 && isWall)
        {
            bottom = Snap(bottom, levelElevation, elevationStep);
            if (bottom > required.MinY + Tolerance)
            {
                bottom -= elevationStep;
            }
            height = RoundUp(Math.Max(height, required.MaxY - bottom), sizeStep);
        }
        else if (elevationStep > 0)
        {
            farFace = Snap(farFace, levelElevation, elevationStep);
            if (farFace < required.MaxZ - Tolerance)
            {
                farFace += elevationStep;
            }
        }

        return new Box3D(centerX - width / 2, bottom, required.MinZ, centerX + width / 2, bottom + height, farFace);
    }

    private static double Snap(double elevation, double level, double step) =>
        level + Math.Round((elevation - level) / step) * step;

    private static double RoundUp(double value, double step) =>
        Math.Max(step, Math.Ceiling((value - Tolerance) / step) * step);
}
