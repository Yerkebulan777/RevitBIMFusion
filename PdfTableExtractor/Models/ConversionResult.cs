namespace PdfTableExtractor.Models;

/// <summary>
/// Представляет результат конвертации таблиц PDF в документ Excel.
/// </summary>
/// <param name="Success">Признак успешного завершения конвертации.</param>
/// <param name="ExcelPath">Путь к сформированному файлу Excel.</param>
/// <param name="TableCount">Количество таблиц, отправленных в Excel.</param>
/// <param name="ErrorMessage">Необязательное описание ошибки.</param>
public sealed record ConversionResult(bool Success, string ExcelPath, int TableCount, string? ErrorMessage = null);