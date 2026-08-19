using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Services;

/// <summary>Замер ширины текста размера во «внутренних единицах» временным текстовым примечанием.</summary>
internal static class TextMeasureService
{
    /// <summary>Создаёт временную текстовую заметку указанным типом, читает ширину, удаляет её.
    /// Заметка создаётся в самом виде, поэтому её ширина уже учитывает масштаб вида
    /// и сравнима напрямую с длиной линии размера (оба значения — в футах модели).</summary>
    public static double MeasureTextWidth(Document doc, View view, string text, ElementId textTypeId)
    {
        using Transaction transaction = new(doc);
        _ = transaction.Start("Измерить ширину текста");

        var note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textTypeId);
        double width = note.Width;
        _ = doc.Delete(note.Id);

        _ = transaction.Commit();
        return width;
    }
}
