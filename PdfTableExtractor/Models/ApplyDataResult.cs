namespace PdfTableExtractor.Models;

/// <summary>
/// Представляет результат переноса данных из Excel в параметры Revit.
/// </summary>
/// <param name="Success">Флаг, указывающий на успешность обновления элементов.</param>
/// <param name="UpdatedCount">Количество элементов, обновлённых без ошибок.</param>
/// <param name="TotalCount">Общее число обработанных элементов.</param>
/// <param name="Message">Понятное пользователю сообщение о результате.</param>
public sealed record ApplyDataResult(bool Success, int UpdatedCount, int TotalCount, string Message);