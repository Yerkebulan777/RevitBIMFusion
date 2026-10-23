using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Core;

internal static class DimLineLogText
{
    public static string FormatGeometry(
        XYZ direction,
        XYZ shiftNormal,
        double alongMin,
        double alongMax,
        double perpOffset)
    {
        string along = FormatFeetAsWholeMm(alongMin) + ".." + FormatFeetAsWholeMm(alongMax);
        return FormatDirection(direction, "H", "H", "V", "V")
            + " n=" + FormatDirection(shiftNormal, "+X", "-X", "+Y", "-Y")
            + " " + along + "/" + FormatFeetAsWholeMm(perpOffset);
    }

    internal static bool IsCardinal(XYZ vector) => GetCardinalDirectionIndex(vector) >= 0;

    internal static string FormatNormal(XYZ vector) => FormatDirection(vector, "+X", "-X", "+Y", "-Y");

    internal static string FormatOpposingShifts(XYZ loser, int loserMm, XYZ winner, int winnerMm, string cmp)
        => FormatNormal(loser) + ":" + FormatDistanceLimit(loserMm) + cmp + FormatNormal(winner) + ":" + FormatDistanceLimit(winnerMm);

    private static string FormatDistanceLimit(int mm) => mm == int.MaxValue ? "max" : mm.ToString(CultureInfo.InvariantCulture);

    private static string FormatDirection(XYZ vector, string plusX, string minusX, string plusY, string minusY)
        => GetCardinalDirectionIndex(vector) switch
        {
            0 => plusX,
            1 => minusX,
            2 => plusY,
            3 => minusY,
            _ => FormatAngle(vector),
        };

    private static string FormatAngle(XYZ vector)
    {
        int degree = (int)Math.Round(
            Math.Atan2(vector.Y, vector.X) * 180.0 / Math.PI,
            MidpointRounding.AwayFromZero);
        return degree.ToString("0") + "°";
    }

    private static int GetCardinalDirectionIndex(XYZ vector)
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

    internal static string FormatFeetAsWholeMm(double feet)
        => UnitManager.FootToWholeMm(feet).ToString("0", CultureInfo.InvariantCulture);

    internal static string FormatMillimeters(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);

    internal static string FormatOffsetReason(double baseMm, double gapMm, double shapeMm, double shortMm)
    {
        string why = "база" + FormatMillimeters(baseMm);
        if (gapMm != 0)
        {
            why += "+зазор" + FormatMillimeters(gapMm);
        }

        if (shapeMm != 0)
        {
            why += "+форма" + FormatMillimeters(shapeMm);
        }

        if (shortMm != 0)
        {
            why += "-короткая" + FormatMillimeters(-shortMm);
        }

        return "(" + why + ")";
    }

    internal static string DescribeHostSource(bool own, string? adopted)
        => own ? "segment" : adopted is { Length: > 0 } why ? why : "?";

    internal static uint CalculateFingerprint(IEnumerable<DimLine> lines)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;
        string text = string.Join("\n", lines
            .Select(static line => line.TraceId + " " + FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset))
            .OrderBy(static pose => pose, StringComparer.Ordinal));
        uint hash = offsetBasis;
        foreach (char c in text)
        {
            hash = (hash ^ c) * prime;
        }

        return hash;
    }

    internal static string FormatBoundaryIds(DimLine line)
    {
        HashSet<long> own = CollectOwnBoundaryIds(line);
        string ids = string.Join(",", line.BoundaryRawIds.OrderBy(static id => id).Select(raw => FormatHostTag(line, own, raw)));
        return ids.Length == 0 ? string.Empty : "ids=" + ids;
    }

    internal static string FormatBoundaryIdChanges(DimLine previous, DimLine line)
    {
        var before = new HashSet<long>(previous.BoundaryRawIds);
        var after = new HashSet<long>(line.BoundaryRawIds);
        HashSet<long> own = CollectOwnBoundaryIds(line);
        List<string> parts =
        [
            .. after
                .Where(raw => !before.Contains(raw))
                .OrderBy(static id => id)
                .Select(raw => "+" + FormatHostTag(line, own, raw)),
            .. before
                .Where(raw => !after.Contains(raw))
                .OrderBy(static id => id)
                .Select(static raw => "-" + raw),
        ];
        return parts.Count == 0 ? string.Empty : "Δids=" + string.Join(" ", parts);
    }

    internal static HashSet<long> CollectOwnBoundaryIds(DimLine line)
        => [.. line.OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw)];

    internal static string FormatHostTag(DimLine line, HashSet<long> own, long raw)
        => raw + ":" + DescribeHostSource(own.Contains(raw), line.Adopted.TryGetValue(raw, out string? why) ? why : null);

    internal static string FormatOppositeRoomReason(IEnumerable<long> roomIds)
    {
        string rooms = JoinDistinctIds(roomIds);
        return rooms.Length == 0 ? "opposite" : "opposite:" + rooms;
    }

    private static string JoinDistinctIds(IEnumerable<long> ids)
        => string.Join("+", ids.Where(static id => id > 0).Distinct().OrderBy(static id => id));
}
