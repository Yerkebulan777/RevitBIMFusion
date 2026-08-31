using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimensionLayoutDebug
{
    internal const string PlacedOutlineName = "11 DIM Place";

    internal static readonly Color _placedOutlineColor = new(0, 200, 0);

    internal static readonly string[] _debugStyleNames = new[] { PlacedOutlineName };

    internal static void DrawPlacedOutlines(ViewPlan view, ILogger? logger, IReadOnlyList<TextOutline> outlines, double cutZ)
    {
        Document doc = view.Document;
        double minLength = doc.Application.ShortCurveTolerance;

        Element style = doc.GetElement(PlanDebugLineHelper.EnsureLineStyle(doc, PlacedOutlineName, _placedOutlineColor));

        OverrideGraphicSettings overrides = new OverrideGraphicSettings().SetProjectionLineColor(_placedOutlineColor).SetProjectionLineWeight(PlanDebugLineHelper.ThinWeight);

        foreach (TextOutline outline in outlines)
        {
            PlanElementOutline worldBox = outline.ToWorldBox();
            XYZ[] corners = PlanSectionOutline.Corners(worldBox, cutZ);
            for (int i = 0; i < corners.Length; i++)
            {
                XYZ start = corners[i];
                XYZ end = corners[(i + 1) % corners.Length];
                if (start.DistanceTo(end) < minLength)
                {
                    continue;
                }

                PlanDebugLineHelper.TryDraw(doc, view, Line.CreateBound(start, end), overrides, style);
            }
        }
    }
}
