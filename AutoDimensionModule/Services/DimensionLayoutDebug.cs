using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionLayoutDebug
{
    private readonly View _view;
    private readonly ILogger? _logger;
    private readonly double _minLength;
    private readonly Stroke _short;
    private readonly Stroke _long;
    private readonly Stroke _locked;
    private readonly Stroke _placed;

    internal DimensionLayoutDebug(View view, ILogger? logger)
    {
        Document doc = view.Document;
        _view = view;
        _logger = logger;
        _minLength = doc.Application.ShortCurveTolerance;
        _short = Bind(doc, DebugWorksets.ShortName, DebugWorksets.ShortColor);
        _long = Bind(doc, DebugWorksets.LongName, DebugWorksets.LongColor);
        _locked = Bind(doc, DebugWorksets.TextOutlineName, DebugWorksets.TextOutlineColor);
        _placed = Bind(doc, DebugWorksets.PlacedOutlineName, DebugWorksets.PlacedOutlineColor);
    }

    internal void DrawClasses(Line curve, IReadOnlyList<DimensionTextLayoutSegment> segments, double width)
    {
        XYZ originXyz = curve.IsBound ? curve.GetEndPoint(0) : curve.Origin;
        IReadOnlyList<DimensionClassSpan> spans = DimensionClassSpans.Collect(
            TopologyXyz.ToTopologyPoint(originXyz),
            TopologyXyz.ToTopologyPoint(curve.Direction),
            segments,
            width);
        foreach (DimensionClassSpan span in spans)
        {
            Stroke stroke = span.IsShort ? _short : _long;
            DrawBound(
                TopologyXyz.ToXyz(span.Start, originXyz.Z),
                TopologyXyz.ToXyz(span.End, originXyz.Z),
                stroke,
                span.IsShort ? "short dimension" : "long dimension");
        }
    }

    internal void DrawOutlines(IReadOnlyList<TextOutline> outlines, bool placed)
    {
        Stroke stroke = placed ? _placed : _locked;
        foreach (TextOutline outline in outlines)
        {
            IReadOnlyList<TopologyPoint> corners = outline.Corners();
            for (int i = 0; i < corners.Count; i++)
            {
                DrawBound(
                    TopologyXyz.ToXyz(corners[i]),
                    TopologyXyz.ToXyz(corners[(i + 1) % corners.Count]),
                    stroke,
                    "text outline");
            }
        }
    }

    private void DrawBound(XYZ start, XYZ end, Stroke stroke, string context)
    {
        if (start.DistanceTo(end) < _minLength)
        {
            return;
        }

        _ = PlanDebugLineHelper.TryDraw(
            _view.Document,
            _view,
            Line.CreateBound(start, end),
            stroke.Overrides,
            stroke.Style,
            _logger,
            out _,
            context);
    }

    private static Stroke Bind(Document doc, string name, Color color)
    {
        ElementId id = PlanDebugLineHelper.EnsureLineStyle(doc, name, color);
        return new Stroke(
            doc.GetElement(id),
            new OverrideGraphicSettings()
                .SetProjectionLineColor(color)
                .SetProjectionLineWeight(PlanDebugLineHelper.ThinWeight));
    }

    private readonly record struct Stroke(Element Style, OverrideGraphicSettings Overrides);
}
