using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class LabelMetricsExtensions
{
    internal static LabelMetrics WithVisibleTextWidth(this LabelMetrics metrics, VisibleText text) =>
        metrics with { Width = LabelLayoutConfig.CalculateReferenceWidth(metrics.Width, text, metrics.SidePad) };

    internal static TextOutline CreateProxyOutline(this LabelMetrics metrics, XYZ textPoint, XYZ along)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(along);
        return new TextOutline(textPoint, axis, metrics.Width, metrics.Height, metrics.BottomPad) { GlyphLift = metrics.GlyphLift, TopPad = metrics.TopPad };
    }
}

internal readonly record struct TextOutline(XYZ TextPoint, XYZ Along, double Width, double Height, double BottomPad = 0)
{
    internal ElementId? DimensionId { get; init; }

    internal double GlyphLift { get; init; }

    internal double TopPad { get; init; }

    internal XYZ Axis => Along.Normalize();
    internal XYZ Up => XYZ.BasisZ.CrossProduct(Axis);
    internal double GlyphHeight => Height - BottomPad - TopPad;
    internal XYZ Center => TextPoint + (Up * (GlyphLift - BottomPad + (Height / 2)));

    internal LabelQuad ToQuad() => new(new LabelPoint(Center.X, Center.Y), new LabelPoint(Axis.X, Axis.Y), Width / 2, Height / 2);
}
