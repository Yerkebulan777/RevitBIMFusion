using Autodesk.Revit.DB;

namespace PdfTableExtractor.Models;

/// <summary>
/// Лёгкая модель параметра Revit для отображения в интерфейсе.
/// </summary>
/// <param name="Name">Отображаемое имя параметра.</param>
/// <param name="Definition">Базовое определение параметра Revit.</param>
public sealed record RevitParameterInfo(string Name, Definition Definition);