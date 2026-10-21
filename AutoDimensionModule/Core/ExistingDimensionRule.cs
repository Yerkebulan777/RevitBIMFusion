namespace AutoDimensionModule.Core;

// Правило очистки без Revit: решает, что Run удалит. Чтение метки, lock и ссылок — в ExistingLinearDimensionPolicy.
internal static class ExistingDimensionRule
{
    // Свой размер удаляется всегда, даже по осям: иначе Grid-цепочка копится с каждым Run.
    // Чужой сохраняется, если заблокирован или осей строго больше прочих ссылок; при равенстве — удаляется.
    internal static bool IsKept(bool marked, bool locked, int gridReferences, int otherReferences)
        => !marked && (locked || gridReferences > otherReferences);
}
