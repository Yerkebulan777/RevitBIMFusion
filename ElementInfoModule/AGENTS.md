# ElementInfoModule

> Формат текста — [`ElementInfo.md`](../Docs/ElementInfo.md).

Кнопка **PARAMS** (хост). Есть выделение — берётся оно; пустое — `PickObjects`, отмена без текста. В буфер — экземпляры категорий Model и Annotation (размеры и прочие аннотации) и линии (`CurveElement`) с `Location` или габаритом; у линии ещё стиль и длина, с именем параметра. Итоговое окно — число элементов и по категориям, без фразы про буфер. Сортировка и текст — `ElementInfoText` (тест в `AutoDimensionModule.Tests`), параметры — `ElementInfoReader`.
