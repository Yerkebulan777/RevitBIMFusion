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

        // Та же ось, нормаль сдвига назад.
        internal AxisSpan Reversed => this with { ShiftNormal = ShiftNormal.Negate(), PerpOffset = -PerpOffset };
    }

    // Ось отрезка в базисе direction / shiftNormal. Концы упорядочены вдоль direction.
    internal static AxisSpan Of(XYZ start, XYZ end, XYZ direction, XYZ shiftNormal)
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

    internal static XYZ PointAt(AxisSpan span, double along, double cutZ = 0)
    {
        XYZ alongVector = span.Direction * along;
        XYZ offsetVector = span.ShiftNormal * span.PerpOffset;
        XYZ elevation = XYZ.BasisZ * cutZ;
        return alongVector + offsetVector + elevation;
    }

    internal static XyBox PaddedEnvelope(AxisSpan span, double pad)
    {
        XYZ start = PointAt(span, span.AlongMin);
        XYZ end = PointAt(span, span.AlongMax);
        return XyBox.FromCorners(start.X, start.Y, end.X, end.Y, pad);
    }

    // 05 после границ: у пары с меньшим углом осей [RoomCornerStitchMinDeg..MaxDeg] ближайшие торцы не дальше RoomCornerStitchMaxGapMm
    // сходятся в пересечение осей (удлинение или подрезка). Пары — по порядку линий: торец берёт первую подходящую, сшивается один раз.
    // Пара отменяется, если линия вывернется или станет короче минимума этапа 06. Invisible не участвует. Вход не меняется.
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

                XYZ startA = End(a, atMax: false);
                XYZ endA = End(a, atMax: true);
                XYZ startB = End(b, atMax: false);
                XYZ endB = End(b, atMax: true);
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
                    Note("stay angle");
                    continue;
                }

                if (best is not (bool stitchAtMaxA, bool stitchAtMaxB, _))
                {
                    Note(nearestGap > gapFt ? "stay gap" : "stay endpoint-used");
                    continue;
                }

                // Параллельные (угол сшивания от 0°) пересечения не имеют.
                if (PlanarMath.LineIntersection(startA, a.Direction, startB, b.Direction, 1e-9) is not XYZ corner)
                {
                    Note("stay no-intersection");
                    continue;
                }

                if (MoveEnd(a, stitchAtMaxA, corner) is not DimLine movedA
                    || MoveEnd(b, stitchAtMaxB, corner) is not DimLine movedB)
                {
                    Note("stay invalid-length", corner);
                    continue;
                }

                lines[i] = movedA;
                lines[j] = movedB;
                stitched.Add((i, stitchAtMaxA));
                stitched.Add((j, stitchAtMaxB));
                Note("joined", corner);

                void Note(string outcome, XYZ? intersection = null)
                {
                    if (!logPairs)
                    {
                        return;
                    }

                    double angleDeg = Math.Acos(Math.Min(1, cos)) * 180 / Math.PI;
                    string message = FormattableString.Invariant($"#{a.TraceId}x#{b.TraceId} corner {outcome} angle={angleDeg:0.######}deg gap={UnitManager.FootToMm(nearestGap, 6):0.######}mm");
                    message += FormattableString.Invariant($" limits={DimensionThresholds.RoomCornerStitchMinDeg:0.######}..{DimensionThresholds.RoomCornerStitchMaxDeg:0.######}deg/{DimensionThresholds.RoomCornerStitchMaxGapMm:0.######}mm");
                    message += " | A " + Geometry(a, startA, endA) + " | B " + Geometry(b, startB, endB);
                    if (!outsideAngle && best is { } selected)
                    {
                        message += FormattableString.Invariant($" | selected={(selected.AtMaxA ? "max" : "min")}/{(selected.AtMaxB ? "max" : "min")} gap={UnitManager.FootToMm(selected.Gap, 6):0.######}mm");
                    }

                    if (intersection is not null)
                    {
                        message += " intersection=" + Point(intersection);
                        if (best is { } ends)
                        {
                            double lengthA = ends.AtMaxA ? intersection.DotProduct(a.Direction) - a.AlongMin : a.AlongMax - intersection.DotProduct(a.Direction);
                            double lengthB = ends.AtMaxB ? intersection.DotProduct(b.Direction) - b.AlongMin : b.AlongMax - intersection.DotProduct(b.Direction);
                            message += FormattableString.Invariant($" lengths={UnitManager.FootToMm(lengthA, 6):0.######}/{UnitManager.FootToMm(lengthB, 6):0.######}mm");
                        }
                    }

                    DimLineJournal.Note(DimLineStyles.CornerJoin, message);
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
            PointAt(line.Span, line.AlongMin, cutZ), PointAt(line.Span, line.AlongMax, cutZ)))];
        var neighbors = new DimensionLineIds.NeighborEndIndex(segments);
        HashSet<long>[] hosts = [.. lines.Select(static line => new HashSet<long>(line.OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw)))];
        HashSet<ElementId>[] adopted = [.. lines.Select(static _ => new HashSet<ElementId>())];
        var probed = new Dictionary<(int Line, long X, long Y), IReadOnlyList<ElementId>>();
        bool log = DimLineJournal.IsDebugEnabled(DimStep.CornerJoin);
        for (int own = 0; own < lines.Count; own++)
        {
            if (lines[own].Weight == BoundaryWeight.Invisible)
            {
                continue;
            }

            AdoptAt(segments[own].Start);
            AdoptAt(segments[own].End);

            void AdoptAt(XYZ point)
            {
                neighbors.CollectNear(point, hit =>
                {
                    if (hit == own || lines[hit].Weight == BoundaryWeight.Invisible
                        || !DimensionLineIds.IsCornerAt(segments[own], segments[hit], point, perpendicularOnly: false))
                    {
                        return;
                    }

                    AdoptCandidates(ProbeAt(own, point));
                    AdoptCandidates(ProbeAt(hit, point));

                    void AdoptCandidates(IReadOnlyList<ElementId> candidates)
                    {
                        foreach (ElementId id in candidates)
                        {
                            if (id == ElementId.InvalidElementId)
                            {
                                continue;
                            }

                            long raw = ElementIdHelper.GetRaw(id);
                            if (hosts[hit].Contains(raw))
                            {
                                adopted[own].Add(id);
                            }
                            if (hosts[own].Contains(raw))
                            {
                                adopted[hit].Add(id);
                            }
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

        IReadOnlyList<ElementId> ProbeAt(int line, XYZ point)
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
                DimLineJournal.Note(DimLineStyles.CornerJoin,
                    FormattableString.Invariant($"#{lines[line].TraceId} corner-probe point={Point(point)} square={DimensionThresholds.RoomSquareMm:0.######}mm hits={hits}"));
            }
            return candidates;
        }
    }

    private static string Geometry(DimLine line, XYZ start, XYZ end)
        => FormattableString.Invariant($"dir=({line.Direction.X:0.######},{line.Direction.Y:0.######}) ends={Point(start)}..{Point(end)} weight={line.Weight}")
            + FormattableString.Invariant($" min={line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)):0.######}mm");

    private static string Point(XYZ point)
        => FormattableString.Invariant($"({UnitManager.FootToMm(point.X, 6):0.######},{UnitManager.FootToMm(point.Y, 6):0.######})");

    private static XYZ End(DimLine line, bool atMax)
    {
        double along = atMax ? line.AlongMax : line.AlongMin;
        return PointAt(line.Span, along);
    }

    // null — торец перешёл бы за другой или линия короче минимума веса (правило DropShort).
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
