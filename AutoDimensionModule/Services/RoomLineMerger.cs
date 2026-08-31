using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static partial class RoomLineMerger
{
    private static readonly double _invisibleMergePerpFt = UnitManager.MmToFoot(DimensionThresholds.InvisibleMergePerpMm);

    private static double ResolveCollinearGapFt(RoomLine left, RoomLine right)
    {
        if (left.Weight != BoundaryWeight.RoomHole && right.Weight != BoundaryWeight.RoomHole)
        {
            return UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        }

        // Δcollinear-порог пары с RoomHole = 3000 мм
        return UnitManager.MmToFoot(DimensionThresholds.HoleCollinearMergeGap);
    }

    // Δperp-порог пары — по средней длине двух линий: ступени ResolveMergePerpGapMm
    // (L ≤ 3 м → 300, ≤ 5 м → 500, иначе 1000). InvisibleMergePerpMm — пара с Invisible (шаги 2 и 6).
    private static double ResolvePerpGapFt(RoomLine left, RoomLine right)
    {
        double averageLength = (Length(left) + Length(right)) / 2.0;
        return UnitManager.MmToFoot(DimensionThresholds.ResolveMergePerpGapMm(UnitManager.FootToMm(averageLength)));
    }


    public static List<RoomLine> MergeInsideRoom(IReadOnlyList<RoomLine> roomLines)
    {
        if (!IsSmallRoom(roomLines))
        {
            return MergeCore(roomLines, applyMinimumOffset: false);
        }

        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(roomLines);
        List<RoomLine> localMerged = MergeCore(visibleLines, applyMinimumOffset: false);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Сканирование пар по индексам до фикспоинта: первая допустимая пара склеивается сразу,
    // порядок склейки не важен — важны только пороги и жадность до конца (проход без склеек).
    // Шаг 6 получает линии после дотяга шага 3 — Invisible доходит; отсев по весу на стадии 07.
    public static List<RoomLine> Merge(IReadOnlyList<RoomLine> rawLines) => MergeCore(rawLines, applyMinimumOffset: true);

    private static List<RoomLine> MergeCore(IReadOnlyList<RoomLine> rawLines, bool applyMinimumOffset)
    {
        var lines = new List<RoomLine>(rawLines);
        bool mergedAny = true;
        while (mergedAny)
        {
            mergedAny = false;
            for (int idx = 0; idx < lines.Count; idx++)
            {
                for (int jlx = idx + 1; jlx < lines.Count; jlx++)
                {
                    if (IsMergePair(lines[idx], lines[jlx]))
                    {
                        lines[idx] = MergePair(lines[idx], lines[jlx], applyMinimumOffset);
                        lines.RemoveAt(jlx);
                        mergedAny = true;
                        jlx--;
                    }
                }
            }
        }

        return lines;
    }


    private static bool IsSmallRoom(IReadOnlyList<RoomLine> lines) =>
        lines.Count > 0
        && UnitManager.FootSqToMeterSq(lines[0].Dominant.Room.AreaFtSq) < DimensionThresholds.SmallRoomAreaM2;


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
    private static bool IsEntirelyInvisible(RoomLine line) => line.Weight == BoundaryWeight.Invisible;

    // Допуск пары: параллельность и сонаправленные нормали (IsAlmostEqualTo 1e-9), Δperp по средней длине,
    // along-gap. Пороги: ResolveCollinearGapFt (×3 с RoomHole) / ResolvePerpGapFt по средней
    // длине; пара с Invisible — InvisibleMergePerpMm и 1 % от along-gap (шаги 2 и 6;
    // отсев Invisible always — стадия 07, после геометрического фильтра).
    private static bool IsMergePair(RoomLine left, RoomLine right)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        if (!VectorHelper.IsParallel(frame.Direction, item.Direction))
        {
            return false;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            TopologyXyz.ToTopologyPoint(frame.Direction),
            TopologyXyz.ToTopologyPoint(frame.Perpendicular),
            TopologyXyz.ToTopologyPoint(item.Direction),
            TopologyXyz.ToTopologyPoint(item.Perpendicular),
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        double perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        double alongGap = Math.Max(0, Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));

        bool coDirectional = VectorHelper.AreCoDirectional(frame.Perpendicular, item.Perpendicular);
        bool invisible = IsEntirelyInvisible(left) || IsEntirelyInvisible(right);
        double alongMax = ResolveCollinearGapFt(left, right) * (invisible ? DimensionThresholds.InvisibleMergeAlongGapFactor : 1);
        double perpMax = invisible ? _invisibleMergePerpFt : ResolvePerpGapFt(left, right);

        return coDirectional && perpGap <= perpMax && alongGap <= alongMax;
    }

    private static RoomLine MergePair(RoomLine left, RoomLine right, bool applyMinimumOffset)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            TopologyXyz.ToTopologyPoint(frame.Direction),
            TopologyXyz.ToTopologyPoint(frame.Perpendicular),
            TopologyXyz.ToTopologyPoint(item.Direction),
            TopologyXyz.ToTopologyPoint(item.Perpendicular),
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        double frameWeight = Math.Max(frame.MaterialLength, 1e-9);
        double itemWeight = Math.Max(item.MaterialLength * Math.Abs(item.Direction.DotProduct(frame.Direction)), 1e-9);
        double perpOffset = ((frame.PerpOffset * frameWeight) + (itemPerpOffset * itemWeight)) / (frameWeight + itemWeight);
        if (applyMinimumOffset)
        {
            perpOffset = ResolveMinimumOffset(perpOffset, frame, item);
        }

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

    private static double ResolveMinimumOffset(double averagedPerpOffset, RoomLine frame, RoomLine item)
    {
        var constraints = new List<MinimumOffsetConstraint>(frame.Segments.Count + item.Segments.Count);
        AddMinimumOffsetConstraints(frame, frame.Perpendicular, constraints);
        AddMinimumOffsetConstraints(item, frame.Perpendicular, constraints);
        return ResolveMinimumOffset(averagedPerpOffset, constraints);
    }

    private static void AddMinimumOffsetConstraints(
        RoomLine line,
        XYZ framePerpendicular,
        List<MinimumOffsetConstraint> constraints)
    {
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            XYZ boundaryMidpoint = TopologyXyz.ToPlanar(segment.Segment.Evaluate(0.5, true));
            double boundaryPerpOffset = boundaryMidpoint.DotProduct(framePerpendicular);
            double roomAreaM2 = UnitManager.FootSqToMeterSq(segment.Room.AreaFtSq);
            double boundaryLengthMm = UnitManager.FootToWholeMm(segment.Segment.ApproximateLength);
            double standardOffsetMm = DimensionThresholds.ResolveRoomOffsetMm(
                roomAreaM2,
                boundaryLengthMm,
                line.Perpendicular.X,
                line.Perpendicular.Y);

            constraints.Add(new MinimumOffsetConstraint(
                boundaryPerpOffset,
                UnitManager.MmToFoot(standardOffsetMm)));
        }
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}
