using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Поза оси в DIM.log. Кардиналь — 1e-9, как XYZ.IsAlmostEqualTo. Склейка параллельности — угол Revit, 0.1°.
internal static class DimLineLogText
{
    public static string Pose(
        XYZ direction,
        XYZ shiftNormal,
        double alongMin,
        double alongMax,
        double perpOffset)
    {
        string along = WholeMm(alongMin) + ".." + WholeMm(alongMax);
        return Label(direction, "H", "H", "V", "V")
            + " n=" + Label(shiftNormal, "+X", "-X", "+Y", "-Y")
            + " " + along + "/" + WholeMm(perpOffset);
    }

    // ±X / ±Y. Тот же разбор, что подпись H/V в позе: иначе диагональ.
    internal static bool IsCardinal(XYZ vector) => CardinalIndex(vector) >= 0;

    private static string Label(XYZ vector, string plusX, string minusX, string plusY, string minusY)
        => CardinalIndex(vector) switch
        {
            0 => plusX,
            1 => minusX,
            2 => plusY,
            3 => minusY,
            _ => Degree(vector),
        };

    private static string Degree(XYZ vector)
    {
        int degree = (int)Math.Round(
            Math.Atan2(vector.Y, vector.X) * 180.0 / Math.PI,
            MidpointRounding.AwayFromZero);
        return degree.ToString("0") + "°";
    }

    private static int CardinalIndex(XYZ vector)
    {
        if (vector.IsAlmostEqualTo(XYZ.BasisX))
        {
            return 0;
        }

        if (vector.IsAlmostEqualTo(XYZ.BasisX.Negate()))
        {
            return 1;
        }

        if (vector.IsAlmostEqualTo(XYZ.BasisY))
        {
            return 2;
        }

        if (vector.IsAlmostEqualTo(XYZ.BasisY.Negate()))
        {
            return 3;
        }

        return -1;
    }

    private static string WholeMm(double feet) => UnitManager.FootToWholeMm(feet).ToString("0");

    // Сегмент линии важнее принятого Id: стена уже принадлежит комнате этой грани.
    internal static string HostWhy(IEnumerable<long> segmentRooms, string? adopted)
    {
        string rooms = JoinIds(segmentRooms);
        if (rooms.Length > 0)
        {
            return "segment:" + rooms;
        }

        return adopted is { Length: > 0 } why ? why : "?";
    }

    internal static string OppositeWhy(IEnumerable<long> roomIds)
    {
        string rooms = JoinIds(roomIds);
        return rooms.Length == 0 ? "opposite" : "opposite:" + rooms;
    }

    private static string JoinIds(IEnumerable<long> ids)
        => string.Join("+", ids.Where(static id => id > 0).Distinct().OrderBy(static id => id));
}
