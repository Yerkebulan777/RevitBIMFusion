using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class DimensionTextPositions
{
    // WHY: у цепочки / equality / ordinate / spot slope getter бросает InvalidOperationException.
    internal static bool TryRead(Dimension dimension, DimensionSegment? segment, out XYZ position)
    {
        try
        {
            position = segment is not null ? segment.TextPosition : dimension.TextPosition;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            position = XYZ.Zero;
            return false;
        }
    }
}
