using System.Globalization;
using System.Text;
using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Read-only диагностика текста. Недоступное API-свойство не прерывает перенос размера.</summary>
internal static class DimensionCopyTextLog
{
    internal static string Capture(Document doc, long dimensionId)
    {
        return Read(() =>
        {
            if (doc.GetElement(ElementIdHelper.Create(dimensionId)) is not Dimension dimension)
            {
                return "dimension unavailable";
            }

            var text = new StringBuilder();
            text.Append("type ").Append(dimension.GetTypeId())
                .Append(", view ").Append(dimension.OwnerViewId)
                .Append(", scale ").Append(Read(() => ((View)doc.GetElement(dimension.OwnerViewId)).Scale.ToString(CultureInfo.InvariantCulture)));
#if !REVIT2019
            text.Append(", hasLeader ").Append(Read(() => dimension.HasLeader.ToString()));
#endif
            if (dimension.NumberOfSegments <= 1)
            {
                text.Append("; segment 0: value mm ").Append(Read(() => Millimeters(dimension.Value)))
                    .Append(", origin ").Append(Read(() => Point(dimension.Origin)))
                    .Append(", text ").Append(Read(() => Point(dimension.TextPosition)));
#if !REVIT2019
                text.Append(", leader ").Append(Read(() => Point(dimension.LeaderEndPosition)));
#endif
            }
            else
            {
                int index = 0;
                foreach (DimensionSegment segment in dimension.Segments)
                {
                    text.Append("; segment ").Append(index++).Append(": value mm ").Append(Read(() => Millimeters(segment.Value)))
                        .Append(", origin ").Append(Read(() => Point(segment.Origin)))
                        .Append(", text ").Append(Read(() => Point(segment.TextPosition)));
#if !REVIT2019
                    text.Append(", leader ").Append(Read(() => Point(segment.LeaderEndPosition)));
#endif
                }
            }

            return text.ToString();
        });
    }

    internal static string Point(XYZ? point)
        => point is null ? "null" : "(" + Millimeters(point.X) + "," + Millimeters(point.Y) + "," + Millimeters(point.Z) + ") mm";

    internal static string Millimeters(double? feet)
        => feet is double value ? UnitManager.FootToMm(value).ToString("0.###", CultureInfo.InvariantCulture) : "null";

    internal static string SourceGeometry(CopyChainSource source)
    {
        return Read(() =>
        {
            if (source.Line is not { } line || source.Text is null)
            {
                return "no source geometry or text";
            }

            double[] alongs = [.. source.Witnesses.Select(static witness => witness.Along).OrderBy(static along => along)];
            var text = new StringBuilder();
            text.Append("line ").Append(Point(line.Start)).Append(" -> ").Append(Point(line.End));
            foreach (CopySegmentText segment in source.Text.Segments)
            {
                XYZ mid = DimensionCopyGeometry.SegmentMid(line, alongs, segment.Interval, source.Text.Segments.Count == 1);
                text.Append("; interval ").Append(segment.Interval).Append(" mid ").Append(Point(mid));
            }

            return text.ToString();
        });
    }

    private static string Read(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return "unreadable " + ex.GetType().Name + ": " + ex.Message;
        }
    }
}
