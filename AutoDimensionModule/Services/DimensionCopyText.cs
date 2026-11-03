using System.Text;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>
/// Перенос раскладки текста источника на созданную копию: надписи (Prefix/Suffix/Above/Below/ValueOverride),
/// положение текста и конца выноски от середины сегмента (по привязкам). Сегменты сопоставляются 1:1
/// по порядку Origin вдоль линии: порядок Segments после NewDimension Revit не гарантирует.
/// Best effort: несовпадение раскладки не отменяет размер, а возвращается числом пропущенных сегментов.
/// </summary>
internal static class DimensionCopyText
{
    internal readonly record struct Result(int Applied, int Missed, string Detail);

    internal static Result Apply(Dimension created, CopyTextLayout? layout, CopyLinePlan line, IReadOnlyList<double> targetAlongs, DimensionCopyTolerances tolerances)
    {
        if (layout is null || layout.Segments.Count == 0)
        {
            return new Result(0, 0, "no source text");
        }

        bool whole = created.NumberOfSegments <= 1;
        DimensionSegment[] targets = [];
        var snapshot = new DimensionCopyTextLayout.Snapshot(line, targetAlongs, whole);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(
            snapshot, layout, () =>
            {
                targets = [.. created.Segments.Cast<DimensionSegment>()];
                return [.. targets.Select(segment => line.Along(segment.Origin))];
            }, tolerances);
        if (!plan.CanApply)
        {
            return new Result(0, layout.Segments.Count, plan.Detail);
        }

        int applied = 0, missed = 0;
        var detail = new StringBuilder(plan.Detail);
        for (int sourceIndex = 0; sourceIndex < layout.Segments.Count; sourceIndex++)
        {
            CopySegmentText sourceText = layout.Segments[sourceIndex];
            detail.AppendLine().Append("source segment ").Append(sourceIndex)
                .Append(" -> interval ").Append(sourceText.Interval);
            if (plan.Placements[sourceIndex] is not { } placement)
            {
                detail.Append(": target missing");
                missed++;
                continue;
            }

            DimensionSegment? segment = whole ? null : targets[placement.TargetIndex];
            var result = TryApply(created, segment, (placement.Mid, placement.KeepDefaultPosition), sourceText, tolerances);
            detail.Append(": mid ").Append(DimensionCopyTextLog.Point(placement.Mid)).Append("; ").Append(result.Detail);
            if (result.Success)
            {
                applied++;
            }
            else
            {
                missed++;
            }
        }

#if !REVIT2019
        if (plan.HasLeader is bool hasLeader)
        {
            try
            {
                if (created.HasLeader != hasLeader)
                {
                    created.HasLeader = hasLeader;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                detail.AppendLine().Append("hasLeader failed: ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                missed++;
            }
        }
#endif

        return new Result(applied, missed, detail.ToString());
    }

    private static (bool Success, string Detail) TryApply(Dimension dimension, DimensionSegment? segment, (XYZ Mid, bool KeepDefaultPosition) placement, CopySegmentText source, DimensionCopyTolerances tolerances)
    {
        bool ok = true;
        ok &= TrySetText(() => segment is null ? dimension.Prefix : segment.Prefix, value => SetPrefix(dimension, segment, value), source.Prefix);
        ok &= TrySetText(() => segment is null ? dimension.Suffix : segment.Suffix, value => SetSuffix(dimension, segment, value), source.Suffix);
        ok &= TrySetText(() => segment is null ? dimension.Above : segment.Above, value => SetAbove(dimension, segment, value), source.Above);
        ok &= TrySetText(() => segment is null ? dimension.Below : segment.Below, value => SetBelow(dimension, segment, value), source.Below);
        ok &= TrySetText(
            () => segment is null ? dimension.ValueOverride : segment.ValueOverride,
            value => SetValueOverride(dimension, segment, value),
            source.ValueOverride);

        if (placement.KeepDefaultPosition)
        {
            return (ok, "labels applied " + ok + "; text and leader keep default: source within "
                + DimensionCopyTextLog.Millimeters(tolerances.PositionFt) + " mm of midpoint along segment");
        }

        XYZ mid = placement.Mid;
        // Текст — до выноски: перенос текста Revit может перестроить выноску.
        bool labelsApplied = ok;
        var text = TrySetPoint(
            () => segment is null ? dimension.TextPosition : segment.TextPosition,
            point => SetTextPosition(dimension, segment, point),
            mid,
            source.TextOffset,
            tolerances);
        ok &= text.Success;
        string detail = "labels applied " + labelsApplied + "; text " + text.Detail;
#if !REVIT2019
        var leader = TrySetPoint(
            () => segment is null ? dimension.LeaderEndPosition : segment.LeaderEndPosition,
            point => SetLeaderEnd(dimension, segment, point),
            mid,
            source.LeaderOffset,
            tolerances);
        ok &= leader.Success;
        detail += "; leader " + leader.Detail;
#endif
        return (ok, detail);
    }

    /// <summary>Пишется только отличие: повторная запись того же значения Revit всё равно помечает изменение.</summary>
    private static bool TrySetText(Func<string?> read, Action<string> write, string value)
    {
        try
        {
            if (!string.Equals(read() ?? string.Empty, value, StringComparison.Ordinal))
            {
                write(value);
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// Точка копии = середина сегмента копии + XY-смещение источника; Z — текущий у копии (плоскость вида).
    /// Совпадение с текущей (штатной) позицией в допуске TextFt — запись пропускается, текст остаётся «неперемещённым».
    /// </summary>
    private static (bool Success, string Detail) TrySetPoint(Func<XYZ?> read, Action<XYZ> write, XYZ mid, XYZ? offset, DimensionCopyTolerances tolerances)
    {
        if (offset is null)
        {
            return (true, "skip: source point unreadable");
        }

        string detail = "offset " + DimensionCopyTextLog.Point(offset) + ", read target";
        try
        {
            if (read() is not XYZ current)
            {
                return (false, detail + ": null");
            }

            XYZ wanted = new(mid.X + offset.X, mid.Y + offset.Y, current.Z);
            double distance = PlanarMath.DistanceXy(current, wanted);
            detail = "offset " + DimensionCopyTextLog.Point(offset)
                + ", before " + DimensionCopyTextLog.Point(current)
                + ", wanted " + DimensionCopyTextLog.Point(wanted)
                + ", distance " + DimensionCopyTextLog.Millimeters(distance)
                + " mm, tolerance " + DimensionCopyTextLog.Millimeters(tolerances.TextFt) + " mm";
            if (distance > tolerances.TextFt)
            {
                detail += ", write";
                write(wanted);
                return (true, detail + " accepted");
            }

            return (true, detail + ", keep: within tolerance");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return (false, detail + ", failed " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void SetPrefix(Dimension dimension, DimensionSegment? segment, string value)
    {
        if (segment is null)
        {
            dimension.Prefix = value;
        }
        else
        {
            segment.Prefix = value;
        }
    }

    private static void SetSuffix(Dimension dimension, DimensionSegment? segment, string value)
    {
        if (segment is null)
        {
            dimension.Suffix = value;
        }
        else
        {
            segment.Suffix = value;
        }
    }

    private static void SetAbove(Dimension dimension, DimensionSegment? segment, string value)
    {
        if (segment is null)
        {
            dimension.Above = value;
        }
        else
        {
            segment.Above = value;
        }
    }

    private static void SetBelow(Dimension dimension, DimensionSegment? segment, string value)
    {
        if (segment is null)
        {
            dimension.Below = value;
        }
        else
        {
            segment.Below = value;
        }
    }

    private static void SetValueOverride(Dimension dimension, DimensionSegment? segment, string value)
    {
        if (segment is null)
        {
            dimension.ValueOverride = value;
        }
        else
        {
            segment.ValueOverride = value;
        }
    }

    private static void SetTextPosition(Dimension dimension, DimensionSegment? segment, XYZ point)
    {
        if (segment is null)
        {
            dimension.TextPosition = point;
        }
        else
        {
            segment.TextPosition = point;
        }
    }

#if !REVIT2019
    private static void SetLeaderEnd(Dimension dimension, DimensionSegment? segment, XYZ point)
    {
        if (segment is null)
        {
            dimension.LeaderEndPosition = point;
        }
        else
        {
            segment.LeaderEndPosition = point;
        }
    }
#endif
}
