namespace Autodesk.Revit.DB;

internal enum BuiltInParameter
{
    TEXT_SIZE,
    TEXT_WIDTH_SCALE,
    TEXT_DIST_TO_LINE,
}

internal sealed class Parameter(double value)
{
    internal double AsDouble() => value;
}

internal sealed class DimensionType(ElementId id, double glyphHeight, double widthFactor, double textOffset = 0)
{
    internal ElementId Id { get; } = id;
    internal string Name { get; } = "Test dimension";
    internal int ParameterReads { get; private set; }
    internal Dictionary<BuiltInParameter, double> Parameters { get; } = new()
    {
        [BuiltInParameter.TEXT_SIZE] = glyphHeight,
        [BuiltInParameter.TEXT_WIDTH_SCALE] = widthFactor,
        [BuiltInParameter.TEXT_DIST_TO_LINE] = textOffset,
    };

    internal Parameter? get_Parameter(BuiltInParameter parameter)
    {
        ParameterReads++;
        return Parameters.TryGetValue(parameter, out double value) ? new Parameter(value) : null;
    }
}
