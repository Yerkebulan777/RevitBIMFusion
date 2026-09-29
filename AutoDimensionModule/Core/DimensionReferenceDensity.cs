namespace AutoDimensionModule.Core;

// Плотность references размера: сколько граней-свидетелей линия отдаёт в NewDimension на погонный метр.
// Единственная формула меры — её берут все этапы, которым нужно сравнить линии по насыщенности размерными точками
// (сейчас счёт пары 09 Встречные, DimLineScore). Число references считает DimensionReferenceCounter.
// Чистая арифметика без Revit API — линкуется в net8-тесты.
internal static class DimensionReferenceDensity
{
    // Реальная плотность, без поправок на короткие линии; нулевая длина — 0.
    internal static double PerMetre(int references, double lengthMm)
        => lengthMm <= 0 ? 0 : references * 1000 / lengthMm;
}
