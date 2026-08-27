using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Запись и сброс позиции текста размера. Раскладку считает AutoDimensionModule.</summary>
public static class DimensionTextShiftHelper
{
    public static bool TrySetTextPosition(Dimension dimension, DimensionSegment? segment, XYZ position, bool requiresLeader)
    {
        try
        {
            if (requiresLeader)
            {
                EnableOffLineText(dimension);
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

    // Критично (Revit API, Docs/AutoDimension.md): DIM_LEADER, затем HasLeader (нет в R19), затем TextPosition.
    // На каждый off-line сегмент: у цепочки HasLeader бросает; не кешировать DIM_LEADER по типу.
    private static void EnableOffLineText(Dimension dimension)
    {
        TryEnableDimLeader(dimension);

#if !REVIT2019
        try
        {
            dimension.HasLeader = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // У цепочки HasLeader может бросить исключение — DIM_LEADER на типе уже выставлен (спека сдвига текста).
        }
#else
        // В API Revit 2019 свойства Dimension.HasLeader нет — выноску включает только параметр DIM_LEADER.
#endif
    }

    private static void TryEnableDimLeader(Dimension dimension)
    {
        try
        {
            Parameter? leader = dimension.DimensionType.get_Parameter(BuiltInParameter.DIM_LEADER)
                ?? dimension.get_Parameter(BuiltInParameter.DIM_LEADER);
            if (leader is { StorageType: StorageType.Integer, IsReadOnly: false })
            {
                _ = leader.Set(1);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // DIM_LEADER на типе/экземпляре может быть недоступен — запись позиции всё равно пробуем.
        }
    }
}
