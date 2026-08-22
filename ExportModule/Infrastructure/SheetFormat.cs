namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Infrastructure;

/// <summary>
/// Канонический размер листа: имя формата (A0, A4, "Custom 297 x 210") и стороны в мм.
/// Короткая сторона — MinMm, длинная — MaxMm.
/// </summary>
public sealed record SheetFormat(string Name, double MinMm, double MaxMm);
