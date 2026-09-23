using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Поза оси в DIM.log. Кардиналь — тот же 1e-9, что XYZ.IsAlmostEqualTo / merge.
internal static class DimLineLogText
{
    public static string Pose(
        XYZ direction,
        XYZ perpendicular,
        double alongMin,
        double alongMax,
        double perpOffset)
    {
        string along = WholeMm(alongMin) + ".." + WholeMm(alongMax);
        return Label(direction, "H", "H", "V", "V")
            + " n=" + Label(perpendicular, "+X", "-X", "+Y", "-Y")
            + " " + along + "/" + WholeMm(perpOffset);
    }

    private static string Label(XYZ vector, string plusX, string minusX, string plusY, string minusY)
    {
        if (vector.IsAlmostEqualTo(XYZ.BasisX))
        {
            return plusX;
        }

        if (vector.IsAlmostEqualTo(XYZ.BasisX.Negate()))
        {
            return minusX;
        }

        if (vector.IsAlmostEqualTo(XYZ.BasisY))
        {
            return plusY;
        }

        if (vector.IsAlmostEqualTo(XYZ.BasisY.Negate()))
        {
            return minusY;
        }

        int degree = (int)Math.Round(
            Math.Atan2(vector.Y, vector.X) * 180.0 / Math.PI,
            MidpointRounding.AwayFromZero);
        return degree.ToString("0") + "°";
    }

    private static string WholeMm(double feet) => UnitManager.FootToWholeMm(feet).ToString("0");
}
