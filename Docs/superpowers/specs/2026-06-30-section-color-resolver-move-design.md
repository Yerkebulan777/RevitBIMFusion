# Перенос SectionColorResolver в CommonUtils

## Решение

- Перенести `SectionColorResolver` из `RevitUtils.Helpers` в `CommonUtils.FileSystem`.
- Удалить старый класс без совместимого прокси.
- Получать папку раздела через `DirectoryLocator.GetBaseDirectory`.
- Хранить только список цветных разделов; остальные разделы считать чёрно-белыми.
- Перевести `SheetProcessorBase` на новый класс.

## Поток данных

`SheetProcessorBase` передаёт директорию экспорта в `SectionColorResolver`.
Resolver получает папку раздела через `DirectoryLocator`, извлекает её имя и
проверяет суффикс без учёта регистра.

## Обработка ошибок

Пустой путь возвращает `false`, как и текущая реализация. Для корректного пути,
не относящегося к цветному разделу, также возвращается `false`.

## Проверка

- Добавить проверки цветного и чёрно-белого разделов в `CommonUtils.Checks`.
- Собрать `Debug.R19`, `Debug.R23` и `Debug.R26`.
- Проверить область изменений через GitNexus `detect_changes`.
