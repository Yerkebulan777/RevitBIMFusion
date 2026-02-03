namespace PdfTableExtractor.Models
{
    /// <summary>
    /// Упрощенная модель строки таблицы.
    /// Хранит текстовые данные ячеек напрямую для максимальной производительности.
    /// </summary>
    public record TableRow
    {
        /// <summary>
        /// Вертикальная позиция строки на странице.
        /// </summary>
        public double VerticalPosition { get; set; }

        /// <summary>
        /// Список текстовых значений ячеек в строке.
        /// </summary>
        public List<string> Cells { get; set; }

        public TableRow(double verticalPosition, List<string> cells)
        {
            VerticalPosition = verticalPosition;
            Cells = cells ?? [];
        }

        public override string ToString()
        {
            return $"Row Y={VerticalPosition:F1}: {Cells.Count} cells";
        }
    }
}
