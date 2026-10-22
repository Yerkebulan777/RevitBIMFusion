using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class TextShiftHelper
{
    public static bool TryEnableTypeLeader(DimensionType type)
    {
        try
        {
            Parameter? leader = type.get_Parameter(BuiltInParameter.DIM_LEADER);
            return leader is { StorageType: StorageType.Integer, IsReadOnly: false } && leader.Set(1);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
    }

    public static bool TrySetTextPosition(Dimension dimension, DimensionSegment? segment, XYZ position, bool requiresLeader)
    {
        try
        {
            if (requiresLeader)
            {
                TryEnableDimLeader(dimension);
            }

            if (segment is not null)
            {
                segment.TextPosition = position;
            }
            else
            {
                dimension.TextPosition = position;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
    }

    private static void TryEnableDimLeader(Dimension dimension)
    {
        try
        {
            Parameter? leader = dimension.get_Parameter(BuiltInParameter.DIM_LEADER);
            if (leader is not { StorageType: StorageType.Integer, IsReadOnly: false } || !leader.Set(1))
            {
                return;
            }

#if !REVIT2019
            if (dimension.NumberOfSegments <= 1)
            {
                dimension.HasLeader = true;
            }
#endif
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
        }
    }
}
