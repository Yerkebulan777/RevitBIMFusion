# ElementInfoModule

> Формат текста — [`ElementInfo.md`](../Docs/ElementInfo.md).

Кнопка **COPY ID** (хост). Есть выделение — берётся оно; пустое — `PickObjects`, отмена без текста. В буфер — имя класса и Id экземпляров категорий Model и Annotation (размеры и прочие аннотации) и линий (`CurveElement`) с `Location` или габаритом (`{Класс} ElementId: {Id}`). Итоговое окно — число элементов и по классам, без фразы про буфер. Сортировка и текст — `ElementInfoText` (тест в `AutoDimensionModule.Tests`), чтение — `ElementInfoReader`.
