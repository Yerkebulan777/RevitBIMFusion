namespace FamilyAutoValidator.Core;

/// <summary>Лист Excel: строки ячеек и ширина колонок.</summary>
public sealed record XlsxSheet(string Name, IReadOnlyList<IReadOnlyList<XlsxCell>> Rows, int ColWidth = 45);
