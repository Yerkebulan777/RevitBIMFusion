namespace FamilyAutoValidator.Core;

/// <summary>Ячейка листа Excel. Стиль: 0 — обычная, 1 — заголовок, 2 — ошибка, 3 — успешно.</summary>
public sealed record XlsxCell(object? Value, int Style = 0);
