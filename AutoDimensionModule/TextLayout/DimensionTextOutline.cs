using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.TextLayout;

internal static class LabelMetricsExtensions
{
    internal static LabelMetrics WithVisibleTextWidth(this LabelMetrics metrics, VisibleText text) =>
        metrics with { Width = LabelLayoutConfig.CalculateReferenceWidth(metrics.Width, text) };

    // Адаптер Revit → TextOutline: обменный тип рамки сам по себе без типов Revit.
    internal static TextOutline CreateProxyOutline(this LabelMetrics metrics, XYZ textPoint, XYZ along)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(along);
        return new TextOutline(new LabelPoint(textPoint.X, textPoint.Y), new LabelPoint(axis.X, axis.Y), metrics.Width, metrics.Height, metrics.BottomPad)
        {
            GlyphLift = metrics.GlyphLift,
            TopPad = metrics.TopPad,
        };
    }
}

// Рамка сохранённого текста между этапами прогона: чистые координаты плана, id размерного элемента — числом.
internal readonly record struct TextOutline(LabelPoint TextPoint, LabelPoint Along, double Width, double Height, double BottomPad = 0)
{
    internal long DimensionId { get; init; }

    internal double GlyphLift { get; init; }

    internal double TopPad { get; init; }

    internal LabelPoint Axis => Along * (1.0 / Along.Length);
    internal LabelPoint Up => Axis.Perp;
    internal LabelPoint Center => TextPoint + (Up * (GlyphLift - BottomPad + (Height / 2)));

    internal LabelQuad ToQuad() => new(Center, Axis, Width / 2, Height / 2);
}
