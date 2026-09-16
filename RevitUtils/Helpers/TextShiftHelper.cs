using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Запись и сброс позиции текста размера. Раскладку считает AutoDimensionModule.</summary>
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

    public static bool TryResetTextPosition(Dimension dimension, DimensionSegment? segment)
    {
        try
        {
            if (segment is not null)
            {
                segment.ResetTextPosition();
            }
            else
            {
                dimension.ResetTextPosition();
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
    }

    // WHY: DIM_LEADER общий для типа; HasLeader у цепочки бросает — не вызывать. Не кешировать DIM_LEADER:
    // ядро может сбросить флаг, поэтому Apply повторяет Set(1) идемпотентно и не трогает прочие параметры типа.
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
            // DIM_LEADER на типе/экземпляре может быть недоступен — запись позиции всё равно пробуем.
        }
    }
}
