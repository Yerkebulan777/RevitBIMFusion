using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private static readonly double _parallelTolerance = Math.Sin(RoomLineAngleTolerance.Degrees * Math.PI / 180.0);
    private static readonly double _collinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double _roomHoleCollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);
    private static readonly double _invisibleMergePerpFt = UnitManager.MmToFoot(DimensionThresholds.InvisibleMergePerpMm);

    private static double ResolveCollinearGapFt(RoomLine left, RoomLine right) =>
        left.Weight == BoundaryWeight.RoomHole || right.Weight == BoundaryWeight.RoomHole
            ? _roomHoleCollinearGapFt
            : _collinearGapFt;

    // Δperp-порог пары — по средней длине двух линий: ступени ResolveMergePerpGapMm
    // (300 / 500 / 1000 мм). Пары с Invisible — плоский порог, без ступеней.
    private static double ResolvePerpGapFt(RoomLine left, RoomLine right)
    {
        double averageLength = (Length(left) + Length(right)) / 2.0;
        return UnitManager.MmToFoot(DimensionThresholds.ResolveMergePerpGapMm(UnitManager.FootToMm(averageLength)));
    }

    // Только коллинеарная склейка: перпендикулярные концы (угол Г) не дотягиваются.
    public static List<RoomLine> MergeInsideRoom(IReadOnlyList<RoomLine> roomLines)
    {
        if (!IsSmallRoom(roomLines))
        {
            return MergeNearest(roomLines);
        }

        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(roomLines);
        List<RoomLine> localMerged = MergeNearest(visibleLines);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Общий merge всех линий после offset: те же пороги, что у шага 3.
    // Room.Id не смотрим — пара из одной комнаты и из разных равноправны.
    public static List<RoomLine> MergeLines(IReadOnlyList<RoomLine> lines, DimLog log) => MergeNearest(lines, log);

    // Сканирование пар по индексам до фикспоинта: первая допустимая пара склеивается сразу,
    // порядок склейки не важен — важны только пороги и жадность до конца (проход без склеек).
    private static List<RoomLine> MergeNearest(IReadOnlyList<RoomLine> rawLines, DimLog? log = null)
    {
        var lines = new List<RoomLine>(rawLines);
        var merges = log is null ? null : new StringBuilder();
        int mergeCount = 0;

        bool mergedAny;
        do
        {
            mergedAny = false;
            for (int i = 0; i < lines.Count; i++)
            {
                for (int j = i + 1; j < lines.Count; j++)
                {
                    if (ClassifyPair(lines[i], lines[j], out double alongGap, out double perpGap, out double alongMax, out double perpMax) != "merge")
                    {
                        continue;
                    }

                    if (merges is not null)
                    {
                        AppendPairLine(merges, lines[i], lines[j], alongGap, perpGap, alongMax, perpMax, "merge");
                        mergeCount++;
                    }

                    lines[i] = MergePair(lines[i], lines[j]);
                    lines.RemoveAt(j);
                    mergedAny = true;
                    j--;
                }
            }
        }
        while (mergedAny);

        if (log is not null)
        {
            var skips = new StringBuilder();
            int skipCount = CollectNearbySkips(lines, skips);
            log.Dbg("merge (06): {Merges} pairs{Details}", mergeCount, merges);
            if (skipCount > 0)
            {
                log.Dbg("merge-skip (06): {Near} nearby{Details}", skipCount, skips);
            }
        }

        return lines;
    }

    private static bool IsSmallRoom(IReadOnlyList<RoomLine> lines) =>
        lines.Count > 0
            && UnitManager.FootSqToMeterSq(lines[0].Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2;

    private static (List<RoomLine> Visible, List<RoomLine> Invisible) SeparateInvisible(IReadOnlyList<RoomLine> lines)
    {
        var visible = new List<RoomLine>(lines.Count);
        var invisible = new List<RoomLine>();

        foreach (RoomLine line in lines)
        {
            if (IsEntirelyInvisible(line))
            {
                invisible.Add(line);
            }
            else
            {
                visible.Add(line);
            }
        }

        return (visible, invisible);
    }

    // Вес линии — min по сегментам; Invisible самый низкий приоритет, значит все грани Invisible.
    // Видимость на виде уже свёрнута в вес на шаге 2.5a (Resolve), повторно не проверяется.
    private static bool IsEntirelyInvisible(RoomLine line) =>
        line.Weight == BoundaryWeight.Invisible;

    // Допуск пары: параллельность (sin 3°), сонаправленные нормали, Δperp по средней длине,
    // along-gap. Nearby (лог skip) — в пределах 2× геометрического порога средней длины пары.
    // null — не пара; "merge" / "perp" / "along" / "opposite".
    private static string? ClassifyPair(
        RoomLine left,
        RoomLine right,
        out double alongGap,
        out double perpGap,
        out double alongMax,
        out double perpMax)
    {
        alongGap = 0;
        perpGap = 0;
        alongMax = 0;
        perpMax = 0;

        RoomLine frame = left;
        RoomLine item = right;
        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        if (!SegmentMergePredicate.AreParallel(frame.Direction, item.Direction, _parallelTolerance))
        {
            return null;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        alongGap = Math.Max(0, Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));

        bool opposite = frame.Perpendicular.Dot(item.Perpendicular) <= 0;
        bool invisible = IsEntirelyInvisible(left) || IsEntirelyInvisible(right);
        alongMax = ResolveCollinearGapFt(left, right)
            * (invisible ? DimensionThresholds.InvisibleMergeAlongGapFactor : 1);
        double geomPerpMax = ResolvePerpGapFt(left, right);
        perpMax = invisible ? _invisibleMergePerpFt : geomPerpMax;

        bool nearby = perpGap <= geomPerpMax * 2
            && alongGap <= ResolveCollinearGapFt(left, right) * 2;
        if (!opposite && perpGap <= perpMax && alongGap <= alongMax)
        {
            return "merge";
        }

        if (!nearby)
        {
            return null;
        }

        return opposite ? "opposite" : perpGap > perpMax ? "perp" : "along";
    }

    private static int CollectNearbySkips(IReadOnlyList<RoomLine> lines, StringBuilder skips)
    {
        int count = 0;

        for (int i = 0; i < lines.Count; i++)
        {
            for (int j = i + 1; j < lines.Count; j++)
            {
                string? kind = ClassifyPair(
                    lines[i],
                    lines[j],
                    out double alongGap,
                    out double perpGap,
                    out double alongMax,
                    out double perpMax);
                if (kind is null or "merge")
                {
                    continue;
                }

                AppendPairLine(skips, lines[i], lines[j], alongGap, perpGap, alongMax, perpMax, kind);
                count++;
            }
        }

        return count;
    }

    private static void AppendPairLine(
        StringBuilder builder,
        RoomLine left,
        RoomLine right,
        double alongGap,
        double perpGap,
        double alongMax,
        double perpMax,
        string reason)
    {
        if (builder.Length == 0)
        {
            _ = builder.AppendLine();
        }

        _ = builder.Append("  ")
            .Append(FormatLine(left))
            .Append(" + ")
            .Append(FormatLine(right))
            .Append(" Δperp ").Append(Mm(perpGap)).Append('/').Append(Mm(perpMax))
            .Append(" along ").Append(Mm(alongGap)).Append('/').Append(Mm(alongMax))
            .Append(' ').Append(reason)
            .AppendLine();
    }

    private static string FormatLine(RoomLine line) =>
        TopologyXyz.GetRawElementId(line.Dominant.BoundaryElementId)
        + " " + DimLog.FormatRoomNumber(line.Dominant.Room)
        + " " + line.Weight
        + " " + Mm(Length(line)) + "mm";

    private static int Mm(double feet) => (int)UnitManager.FootToWholeMm(feet);

    private static RoomLine MergePair(RoomLine left, RoomLine right)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        double frameWeight = Math.Max(frame.MaterialLength, 1e-9);
        double itemWeight = Math.Max(item.MaterialLength * Math.Abs(item.Direction.Dot(frame.Direction)), 1e-9);
        double perpOffset = ((frame.PerpOffset * frameWeight) + (itemPerpOffset * itemWeight))
            / (frameWeight + itemWeight);

        var segments = new List<RoomBoundarySegment>(frame.Segments.Count + item.Segments.Count);
        segments.AddRange(frame.Segments);
        segments.AddRange(item.Segments);

        return new RoomLine(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            perpOffset,
            segments);
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}
