using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>
/// Перенос раскладки текста источника на созданную копию: надписи (Prefix/Suffix/Above/Below/ValueOverride),
/// положение текста и конца выноски от Origin сегмента. Сегменты сопоставляются по Origin в XY,
/// а не по индексу: порядок Segments после NewDimension Revit не гарантирует.
/// Best effort: несовпадение раскладки не отменяет размер, а возвращается числом пропущенных сегментов.
/// </summary>
internal static class DimensionCopyText
{
    internal readonly record struct Result(int Applied, int Missed, string Detail);

    internal static Result Apply(Dimension created, CopyTextLayout? layout, DimensionCopyTolerances tolerances)
    {
        if (layout is null || layout.Segments.Count == 0)
        {
            return new Result(0, 0, "no source text");
        }

        var targets = new List<(DimensionSegment? Segment, XYZ Origin)>();
        if (created.NumberOfSegments > 1)
        {
            foreach (DimensionSegment segment in created.Segments)
            {
                targets.Add((segment, segment.Origin));
            }
        }
        else
        {
            targets.Add((null, created.Origin));
        }

        // Origin — середина сегмента; witness копии совпадают в PositionFt, поэтому середина — в нём же.
        int[]? map = DimensionCopyGeometry.MatchSegmentOrigins(
            [.. layout.Segments.Select(static segment => segment.Origin)],
            [.. targets.Select(static target => target.Origin)],
            tolerances.PositionFt * 2);
        if (map is null)
        {
            return new Result(0, layout.Segments.Count, "segments " + targets.Count + " != " + layout.Segments.Count);
        }

        int applied = 0, missed = 0;
        for (int index = 0; index < map.Length; index++)
        {
            (DimensionSegment? segment, XYZ origin) = targets[map[index]];
            if (TryApply(created, segment, origin, layout.Segments[index], tolerances))
            {
                applied++;
            }
            else
            {
                missed++;
            }
        }

#if !REVIT2019
        if (layout.HasLeader is bool hasLeader && created.NumberOfSegments <= 1)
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
                missed++;
            }
        }
#endif

        return new Result(applied, missed, missed > 0 ? "text not fully applied" : string.Empty);
    }

    private static bool TryApply(
        Dimension dimension,
        DimensionSegment? segment,
        XYZ origin,
        CopySegmentText source,
        DimensionCopyTolerances tolerances)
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

        // Текст — до выноски: перенос текста Revit может перестроить выноску.
        ok &= TrySetPoint(
            () => segment is null ? dimension.TextPosition : segment.TextPosition,
            point => SetTextPosition(dimension, segment, point),
            origin,
            source.TextOffset,
            tolerances);
#if !REVIT2019
        ok &= TrySetPoint(
            () => segment is null ? dimension.LeaderEndPosition : segment.LeaderEndPosition,
            point => SetLeaderEnd(dimension, segment, point),
            origin,
            source.LeaderOffset,
            tolerances);
#endif
        return ok;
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
    /// Точка копии = Origin копии + XY-смещение источника; Z — текущий у копии (плоскость вида).
    /// Совпадение с позицией по умолчанию в допуске — запись пропускается, текст остаётся «неперемещённым».
    /// </summary>
    private static bool TrySetPoint(Func<XYZ?> read, Action<XYZ> write, XYZ origin, XYZ? offset, DimensionCopyTolerances tolerances)
    {
        if (offset is null)
        {
            return true;
        }

        try
        {
            if (read() is not XYZ current)
            {
                return false;
            }

            XYZ wanted = new(origin.X + offset.X, origin.Y + offset.Y, current.Z);
            if (PlanarMath.DistanceXy(current, wanted) > tolerances.PositionFt)
            {
                write(wanted);
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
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
