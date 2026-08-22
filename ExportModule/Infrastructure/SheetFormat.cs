namespace DrawingExportModule.Infrastructure;

/// <summary>
/// Канонический размер листа: имя формата (A0, A4, "Custom 297 x 210") и стороны в мм.
/// Короткая сторона — MinMm, длинная — MaxMm.
/// </summary>
public sealed record SheetFormat(string Name, double MinMm, double MaxMm);
