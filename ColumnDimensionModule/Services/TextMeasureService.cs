using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Services;

/// <summary>Замер модельной ширины текста размера временным текстовым примечанием.</summary>
internal static class TextMeasureService
{
    /// <summary>Создаёт временную текстовую заметку, переводит её ширину в модельные единицы и удаляет.</summary>
    public static double MeasureTextWidth(Document doc, View view, string text, ElementId textTypeId, int viewScale)
    {
        using Transaction transaction = new(doc);
        _ = transaction.Start("Измерить ширину текста");

        var note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textTypeId);
        double width = note.Width;
        _ = doc.Delete(note.Id);

        _ = transaction.Commit();
        return width * viewScale;
    }
}
