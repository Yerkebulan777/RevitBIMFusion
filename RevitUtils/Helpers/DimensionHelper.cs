using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

/// <summary>
/// Утилиты для создания линейных размеров и размерных цепочек на основе геометрии элементов.
/// </summary>
public static class DimensionHelper
{
    private const double Epsilon = 1e-9;

    /// <summary>Создает размер по линии и массиву геометрических ссылок с опциональным смещением.</summary>
    public static Dimension? CreateDimension(View view, Line line, ReferenceArray references, DimensionType? dimensionType = null, XYZ? offset = null, ILogger? logger = null)
    {
        if (view is null || line is null || references is null || references.Size < 2 || !line.IsBound || line.Length < Epsilon)
        {
            logger?.LogWarning("Создание размера отменено: некорректные параметры (ссылок: {Count})", references?.Size ?? 0);
            return null;
        }

        Document doc = view.Document;
        try
        {
            if (doc.IsModifiable)
            {
                return CreateAndMoveDimension(doc, view, line, references, dimensionType, offset);
            }

            using Transaction transaction = new(doc, "Создать размер");
            if (transaction.Start() != TransactionStatus.Started)
            {
                logger?.LogWarning("Не удалось открыть транзакцию создания размера");
                return null;
            }

            Dimension? dimension = CreateAndMoveDimension(doc, view, line, references, dimensionType, offset);
            _ = transaction.Commit();
            return dimension;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning("Не удалось создать размер: {Message}", ex.Message);
            return null;
        }
    }

    /// <summary>Создает размер по линии и коллекции ссылок с опциональным смещением.</summary>
    public static Dimension? CreateDimension(View view, Line line, IEnumerable<Reference> references, DimensionType? dimensionType = null, XYZ? offset = null, ILogger? logger = null)
    {
        var array = new ReferenceArray();
        foreach (Reference reference in references)
        {
            if (reference is not null)
            {
                array.Append(reference);
            }
        }

        return CreateDimension(view, line, array, dimensionType, offset, logger);
    }


    /// <summary>Возвращает все типы линейных размеров документа.</summary>
    public static List<DimensionType> GetLinearDimensionTypes(Document doc)
        => [.. doc.CollectElements()
            .OfClass(typeof(DimensionType))
            .Cast<DimensionType>()
            .Where(type => type.StyleType == DimensionStyleType.Linear)];


    private static Dimension CreateAndMoveDimension(Document doc, View view, Line line, ReferenceArray references, DimensionType? dimensionType, XYZ? offset)
    {
        Dimension dimension = dimensionType is not null
            ? doc.Create.NewDimension(view, line, references, dimensionType)
            : doc.Create.NewDimension(view, line, references);

        if (offset is not null && !offset.IsZeroLength())
        {
            ElementTransformUtils.MoveElement(doc, dimension.Id, offset);
        }

        return dimension;
    }
}
