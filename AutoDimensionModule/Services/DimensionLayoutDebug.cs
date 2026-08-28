using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimensionLayoutDebug
{
    internal static void DrawPlacedOutlines(View view, ILogger? logger, IReadOnlyList<TextOutline> outlines)
    {
        Document doc = view.Document;
        double minLength = doc.Application.ShortCurveTolerance;
        Element style = doc.GetElement(PlanDebugLineHelper.EnsureLineStyle(
            doc,
            DebugWorksets.PlacedOutlineName,
            DebugWorksets.PlacedOutlineColor));
        var overrides = new OverrideGraphicSettings()
            .SetProjectionLineColor(DebugWorksets.PlacedOutlineColor)
            .SetProjectionLineWeight(PlanDebugLineHelper.ThinWeight);

        foreach (TextOutline outline in outlines)
        {
            PlanElementOutline box = outline.ToWorldBox();
            double z = TopologyXyz.ToXyz(box.Min).Z;
            XYZ[] corners =
            [
                new(box.Min.X, box.Min.Y, z),
                new(box.Max.X, box.Min.Y, z),
                new(box.Max.X, box.Max.Y, z),
                new(box.Min.X, box.Max.Y, z),
            ];
            for (int i = 0; i < corners.Length; i++)
            {
                XYZ start = corners[i];
                XYZ end = corners[(i + 1) % corners.Length];
                if (start.DistanceTo(end) < minLength)
                {
                    continue;
                }

                _ = PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    Line.CreateBound(start, end),
                    overrides,
                    style,
                    logger,
                    out _,
                    "text outline");
            }
        }
    }
}
