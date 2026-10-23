using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineCornerJoin
{
    internal readonly record struct AxisSpan(
        XYZ Direction,
        XYZ ShiftNormal,
        double AlongMin,
        double AlongMax,
        double PerpOffset)
    {
        internal double Length => AlongMax - AlongMin;

        internal AxisSpan Reversed => this with { ShiftNormal = ShiftNormal.Negate(), PerpOffset = -PerpOffset };
    }

    internal static AxisSpan CreateAxisSpan(XYZ start, XYZ end, XYZ direction, XYZ shiftNormal)
    {
        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        return new AxisSpan(
            direction,
            shiftNormal,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            start.DotProduct(shiftNormal));
    }

    internal static XYZ GetPointAt(AxisSpan span, double along, double cutZ = 0)
    {
        XYZ alongVector = span.Direction * along;
        XYZ offsetVector = span.ShiftNormal * span.PerpOffset;
        XYZ elevation = XYZ.BasisZ * cutZ;
        return alongVector + offsetVector + elevation;
    }

    internal static XyBox CreatePaddedBounds(AxisSpan span, double pad)
    {
        XYZ start = GetPointAt(span, span.AlongMin);
        XYZ end = GetPointAt(span, span.AlongMax);
        return XyBox.FromCorners(start.X, start.Y, end.X, end.Y, pad);
    }

    public static List<DimLine> StitchCorners(IReadOnlyList<DimLine> input)
    {
        var lines = new List<DimLine>(input);
        double gapFt = UnitManager.MmToFoot(DimensionThresholds.RoomCornerStitchMaxGapMm) + 1e-9;
        double maxAngleRad = DimensionThresholds.RoomCornerStitchMaxDeg * Math.PI / 180;
        double minAngleRad = DimensionThresholds.RoomCornerStitchMinDeg * Math.PI / 180;
        double cosAtMaxDeg = Math.Cos(maxAngleRad) - 1e-9;
        double cosAtMinDeg = Math.Cos(minAngleRad) + 1e-9;
        bool logPairs = DimLineJournal.IsDebugEnabled(DimStep.CornerJoin);
        var stitched = new HashSet<(int Line, bool AtMax)>();
        for (int i = 0; i < lines.Count; i++)
        {
            for (int j = i + 1; j < lines.Count; j++)
            {
                DimLine a = lines[i];
                DimLine b = lines[j];
                if (a.Weight == BoundaryWeight.Invisible || b.Weight == BoundaryWeight.Invisible)
                {
                    continue;
                }

                double alignment = a.Direction.DotProduct(b.Direction);
                double cos = Math.Abs(alignment);
                bool outsideAngle = cos < cosAtMaxDeg || cos > cosAtMinDeg;
                if (!logPairs && outsideAngle)
                {
                    continue;
                }

                XYZ startA = GetEndpoint(a, atMax: false);
                XYZ endA = GetEndpoint(a, atMax: true);
                XYZ startB = GetEndpoint(b, atMax: false);
                XYZ endB = GetEndpoint(b, atMax: true);
                double nearestGap = double.PositiveInfinity;
                (bool AtMaxA, bool AtMaxB, double Gap)? best = null;
                foreach (bool atMaxA in new[] { false, true })
                {
                    foreach (bool atMaxB in new[] { false, true })
                    {
                        XYZ pointA = atMaxA ? endA : startA;
                        XYZ pointB = atMaxB ? endB : startB;
                        double gap = pointA.DistanceTo(pointB);
                        nearestGap = Math.Min(nearestGap, gap);
                        if (gap <= gapFt && !stitched.Contains((i, atMaxA)) && !stitched.Contains((j, atMaxB))
                            && (best is null || gap < best.Value.Gap))
                        {
                            best = (atMaxA, atMaxB, gap);
                        }
                    }
                }

                if (outsideAngle)
                {
                    LogCornerJoin("stay angle");
                    continue;
                }

                if (best is not (bool stitchAtMaxA, bool stitchAtMaxB, _))
                {
                    LogCornerJoin(nearestGap > gapFt ? "stay gap" : "stay endpoint-used");
                    continue;
                }

                if (PlanarMath.LineIntersection(startA, a.Direction, startB, b.Direction, 1e-9) is not XYZ corner)
                {
                    LogCornerJoin("stay no-intersection");
                    continue;
                }

                if (MoveEnd(a, stitchAtMaxA, corner) is not DimLine movedA
                    || MoveEnd(b, stitchAtMaxB, corner) is not DimLine movedB)
                {
                    LogCornerJoin("stay invalid-length", corner);
                    continue;
                }

                lines[i] = movedA;
                lines[j] = movedB;
                stitched.Add((i, stitchAtMaxA));
                stitched.Add((j, stitchAtMaxB));
                LogCornerJoin("joined", corner);

                void LogCornerJoin(string outcome, XYZ? intersection = null)
                {
                    if (!logPairs)
                    {
                        return;
                    }

                    double angleDeg = Math.Acos(Math.Min(1, cos)) * 180 / Math.PI;
                    string message = FormattableString.Invariant($"#{a.TraceId}x#{b.TraceId} corner {outcome} angle={angleDeg:0.######}deg gap={UnitManager.FootToMm(nearestGap, 6):0.######}mm");
                    message += FormattableString.Invariant($" limits={DimensionThresholds.RoomCornerStitchMinDeg:0.######}..{DimensionThresholds.RoomCornerStitchMaxDeg:0.######}deg/{DimensionThresholds.RoomCornerStitchMaxGapMm:0.######}mm");
                    message += " | A " + DescribeGeometry(a, startA, endA) + " | B " + DescribeGeometry(b, startB, endB);
                    if (!outsideAngle && best is { } selected)
                    {
                        message += FormattableString.Invariant($" | selected={(selected.AtMaxA ? "max" : "min")}/{(selected.AtMaxB ? "max" : "min")} gap={UnitManager.FootToMm(selected.Gap, 6):0.######}mm");
                    }

                    if (intersection is not null)
                    {
                        message += " intersection=" + FormatPoint(intersection);
                        if (best is { } ends)
                        {
                            double lengthA = ends.AtMaxA ? intersection.DotProduct(a.Direction) - a.AlongMin : a.AlongMax - intersection.DotProduct(a.Direction);
                            double lengthB = ends.AtMaxB ? intersection.DotProduct(b.Direction) - b.AlongMin : b.AlongMax - intersection.DotProduct(b.Direction);
                            message += FormattableString.Invariant($" lengths={UnitManager.FootToMm(lengthA, 6):0.######}/{UnitManager.FootToMm(lengthB, 6):0.######}mm");
                        }
                    }

                    DimLineJournal.LogStageMessage(DimLineStyles.CornerJoin, message);
                }
            }
        }

        return lines;
    }

    internal static List<DimLine> AttachIds(
        IReadOnlyList<DimLine> lines,
        double cutZ,
        Func<XYZ, IList<XYZ>, IReadOnlyList<ElementId>> probe)
    {
        DimensionLineIds.BoundSegment[] segments = [.. lines.Select(line => new DimensionLineIds.BoundSegment(
            GetPointAt(line.Span, line.AlongMin, cutZ), GetPointAt(line.Span, line.AlongMax, cutZ)))];
        var neighbors = new DimensionLineIds.NeighborEndIndex(segments);
        HashSet<ElementId>[] adopted = [.. lines.Select(static _ => new HashSet<ElementId>())];
        var probed = new Dictionary<(int Line, long X, long Y), IReadOnlyList<ElementId>>();
        bool log = DimLineJournal.IsDebugEnabled(DimStep.CornerJoin);
        for (int own = 0; own < lines.Count; own++)
        {
            if (lines[own].Weight == BoundaryWeight.Invisible)
            {
                continue;
            }

            AdoptIdsAtCorner(segments[own].Start);
            AdoptIdsAtCorner(segments[own].End);

            void AdoptIdsAtCorner(XYZ point)
            {
                neighbors.CollectNear(point, hit =>
                {
                    if (hit == own || lines[hit].Weight == BoundaryWeight.Invisible
                        || !DimensionLineIds.IsCornerAt(segments[own], segments[hit], point, perpendicularOnly: false))
                    {
                        return;
                    }

                    AdoptCandidates(FindNearbyIds(own, point));
                    AdoptCandidates(FindNearbyIds(hit, point));

                    void AdoptCandidates(IReadOnlyList<ElementId> candidates)
                    {
                        foreach (ElementId id in candidates)
                        {
                            if (id == ElementId.InvalidElementId)
                            {
                                continue;
                            }

                            adopted[own].Add(id);
                            adopted[hit].Add(id);
                        }
                    }
                });
            }
        }

        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            result.Add(adopted[index].Count == 0 ? lines[index] : lines[index].WithAdopted(adopted[index], "corner"));
        }
        return result;

        IReadOnlyList<ElementId> FindNearbyIds(int line, XYZ point)
        {
            var key = (line, (long)Math.Round(UnitManager.FootToMm(point.X)), (long)Math.Round(UnitManager.FootToMm(point.Y)));
            if (probed.TryGetValue(key, out IReadOnlyList<ElementId>? candidates))
            {
                return candidates;
            }

            candidates = probe(point, [segments[line].Start, segments[line].End]);
            probed[key] = candidates;
            if (log)
            {
                string hits = string.Join(",", candidates.Where(static id => id != ElementId.InvalidElementId).Select(ElementIdHelper.GetRaw).OrderBy(static id => id));
                DimLineJournal.LogStageMessage(DimLineStyles.CornerJoin,
                    FormattableString.Invariant($"#{lines[line].TraceId} corner-probe point={FormatPoint(point)} square={DimensionThresholds.RoomSquareMm:0.######}mm hits={hits}"));
            }
            return candidates;
        }
    }

    private static string DescribeGeometry(DimLine line, XYZ start, XYZ end)
        => FormattableString.Invariant($"dir=({line.Direction.X:0.######},{line.Direction.Y:0.######}) ends={FormatPoint(start)}..{FormatPoint(end)} weight={line.Weight}")
            + FormattableString.Invariant($" min={line.Weight.GetMinLengthMm(DimLineLogText.IsCardinal(line.Direction)):0.######}mm");

    private static string FormatPoint(XYZ point)
        => FormattableString.Invariant($"({UnitManager.FootToMm(point.X, 6):0.######},{UnitManager.FootToMm(point.Y, 6):0.######})");

    private static XYZ GetEndpoint(DimLine line, bool atMax)
    {
        double along = atMax ? line.AlongMax : line.AlongMin;
        return GetPointAt(line.Span, along);
    }

    private static DimLine? MoveEnd(DimLine line, bool atMax, XYZ corner)
    {
        double along = corner.DotProduct(line.Direction);
        DimLine moved = atMax ? line with { AlongMax = along } : line with { AlongMin = along };
        if (moved.Length <= 0 || !moved.MeetsMinimumLength)
        {
            return null;
        }

        return moved;
    }
}
