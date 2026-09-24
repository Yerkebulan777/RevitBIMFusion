# ElementInfoModule

> Формат текста — [`Docs/ElementInfo.md`](../Docs/ElementInfo.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: кнопка **INFO** (хост). Выделение уже есть — берётся оно; пустое — `PickObjects`, отмена без текста. В буфер попадают экземпляры категории Model с `Location` или габаритом и линии (`CurveElement`) с тем же условием. У линии в тексте есть стиль линий и длина, оба с именем параметра. Окно в конце — число элементов и число по категориям, без фразы про буфер. Сортировка и текст — `ElementInfoText` (тест в `AutoDimensionModule.Tests`). Чтение параметров — `ElementInfoReader`.
