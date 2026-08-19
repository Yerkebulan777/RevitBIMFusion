using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Services;

/// <summary>Замер ширины текста размера во «внутренних единицах × масштаб» временным текстовым примечанием.</summary>
internal static class TextMeasureService
{
    /// <summary>Создаёт временную текстовую заметку указанным типом, читает ширину, удаляет её.
    /// Ширина домножается на масштаб вида, чтобы сравнение с длиной линии размера шло в одних единицах.</summary>
    public static double MeasureTextWidth(Document doc, View view, string text, ElementId textTypeId, int viewScale)
    {
        using Transaction transaction = new(doc);
        _ = transaction.Start("Измерить ширину текста");

        var note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textTypeId);
        double width = note.Width * viewScale;
        _ = doc.Delete(note.Id);

        _ = transaction.Commit();
        return width;
    }
}
