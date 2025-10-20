namespace PdfTableExtractor.Abstractions;

/// <summary>
/// Предоставляет доступ на чтение к парам «марка/значение» из книги Excel.
/// </summary>
public interface IExcelMarkValueReader
{
    /// <summary>
    /// Считывает сопоставление марки элемента и значения параметра из указанного файла Excel.
    /// </summary>
    /// <param name="excelPath">Абсолютный путь к файлу Excel.</param>
    /// <returns>Словарь, где ключ — марка элемента Revit, а значение — содержимое параметра.</returns>
    IReadOnlyDictionary<string, string> ReadMarkValueMap(string excelPath);
}