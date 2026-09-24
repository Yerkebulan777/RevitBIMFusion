# ElementInfoModule

> Формат текста — [`Docs/ElementInfo.md`](../Docs/ElementInfo.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: кнопка **INFO** (хост). Выделение уже есть — берётся оно; пустое — `PickObjects`, отмена без текста. В буфер попадают только экземпляры категории Model с `Location` или габаритом. Сортировка и текст — `ElementInfoText` (тест в `AutoDimensionModule.Tests`). Чтение параметров — `ElementInfoReader`.
