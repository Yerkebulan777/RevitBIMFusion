using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Core;

// Поза оси в DIM.log. Кардиналь — 1e-9, как XYZ.IsAlmostEqualTo. Склейка линий: параллельность — угол Revit, 0.1°.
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

    internal static string NormalLabel(XYZ vector) => Label(vector, "+X", "-X", "+Y", "-Y");

    // oppose=: проигравшая нормаль и глубина, знак, победившая. int.MaxValue — max.
    internal static string Oppose(XYZ loser, int loserMm, XYZ winner, int winnerMm, string cmp)
        => NormalLabel(loser) + ":" + MaxOrMm(loserMm) + cmp + NormalLabel(winner) + ":" + MaxOrMm(winnerMm);

    private static string MaxOrMm(int mm) => mm == int.MaxValue ? "max" : mm.ToString(CultureInfo.InvariantCulture);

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

    internal static string WholeMm(double feet)
        => UnitManager.FootToWholeMm(feet).ToString("0", CultureInfo.InvariantCulture);

    internal static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);

    // Причина сдвига 07: база и ненулевые поправки; сумма совпадает с Δperp той же строки.
    internal static string OffsetWhy(double baseMm, double gapMm, double shapeMm, double shortMm)
    {
        string why = "база" + Mm(baseMm);
        if (gapMm != 0)
        {
            why += "+зазор" + Mm(gapMm);
        }

        if (shapeMm != 0)
        {
            why += "+форма" + Mm(shapeMm);
        }

        if (shortMm != 0)
        {
            why += "-короткая" + Mm(-shortMm);
        }

        return "(" + why + ")";
    }

    // Свой Id линии важнее принятого: стена уже принадлежит комнате этой грани.
    internal static string HostWhy(bool own, string? adopted)
        => own ? "segment" : adopted is { Length: > 0 } why ? why : "?";

    // Набор Id линии для снимков этапов: свои — segment, принятые — с причиной.
    // FNV-1a 32 бит по TraceId и позам, отсортированным: одинаковые линии дают один отпечаток независимо от порядка.
    internal static uint Fingerprint(IEnumerable<DimLine> lines)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;
        string text = string.Join("\n", lines
            .Select(static line => line.TraceId + " " + Pose(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset))
            .OrderBy(static pose => pose, StringComparer.Ordinal));
        uint hash = offsetBasis;
        foreach (char c in text)
        {
            hash = (hash ^ c) * prime;
        }

        return hash;
    }

    internal static string Ids(DimLine line)
    {
        HashSet<long> own = OwnIds(line);
        string ids = string.Join(",", line.BoundaryRawIds.OrderBy(static id => id).Select(raw => Tag(line, own, raw)));
        return ids.Length == 0 ? string.Empty : "ids=" + ids;
    }

    // Изменение набора Id между снимками: +id:why — принят, -id — снят.
    internal static string IdDelta(DimLine previous, DimLine line)
    {
        var before = new HashSet<long>(previous.BoundaryRawIds);
        var after = new HashSet<long>(line.BoundaryRawIds);
        HashSet<long> own = OwnIds(line);
        List<string> parts =
        [
            .. after
                .Where(raw => !before.Contains(raw))
                .OrderBy(static id => id)
                .Select(raw => "+" + Tag(line, own, raw)),
            .. before
                .Where(raw => !after.Contains(raw))
                .OrderBy(static id => id)
                .Select(static raw => "-" + raw),
        ];
        return parts.Count == 0 ? string.Empty : "Δids=" + string.Join(" ", parts);
    }

    internal static HashSet<long> OwnIds(DimLine line)
        => [.. line.OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw)];

    // Id с причиной одним куском: свои — segment, принятые — их подпись, без неё — ?.
    internal static string Tag(DimLine line, HashSet<long> own, long raw)
        => raw + ":" + HostWhy(own.Contains(raw), line.Adopted.TryGetValue(raw, out string? why) ? why : null);

    internal static string OppositeWhy(IEnumerable<long> roomIds)
    {
        string rooms = JoinIds(roomIds);
        return rooms.Length == 0 ? "opposite" : "opposite:" + rooms;
    }

    private static string JoinIds(IEnumerable<long> ids)
        => string.Join("+", ids.Where(static id => id > 0).Distinct().OrderBy(static id => id));
}
