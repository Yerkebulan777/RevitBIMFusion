# 01 — Отключить пропуск DWG и удалить маркер

ID: 01 · Статус: TODO · Зависит от: — · Приоритет: Critical · Риск: low.

База: `Yerkebulan777/RevitBIMFusion`, `master`, `0df753f35787d094b058ab8795f48722941eb92a`.

## Контекст и зависимости

Пустой маркер и проверка найденных DWG не подтверждают полный состав комплекта. Владелец выбрал экспорт при каждом запуске.

В `DrawingExportModule/Core/ExportRequest.cs` метод `public bool IsFreshOutputAvailable(string revitFilePath, out string outputPath)` вызывается из `WorkerBridge/Commands/ExportWorkerCommand.cs`, `public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)`. При false этот вызывающий метод уже выделяет TEMP RVT и запускает `TaskExecutor`.

В `ExportRequest.FileOutputExtensions` DWG попадает в `_ => []`. После удаления специальной ветки DWG метод уже вернёт false с пустым outputPath. Новый флаг или новая ветка не нужны.

`ExportRequest.DwgCompleteMarkerPath` читается только проверкой актуальности и `DwgExportProcessor.ExportCore`. `OutputFreshness.AreAllFresh(string sourcePath, string directory, string searchPattern, TimeSpan maxAge)` вызывается этой веткой и пятью тестами `AreAllFresh*`. `OutputFreshness.IsFresh(string sourcePath, string outputPath, TimeSpan maxAge)` остаётся для PDF/NWC/IFC/DATA. GitNexus impact метода актуальности: HIGH; основной риск — случайно изменить эти форматы.

## Разрешённые файлы

- `DrawingExportModule/Core/ExportRequest.cs` — удалить ветку DWG и свойство маркера.
- `DrawingExportModule/Processors/DwgExportProcessor.cs` — удалить два обращения к маркеру.
- `CommonUtils/FileSystem/OutputFreshness.cs` — удалить только AreAllFresh.
- `AutoDimensionModule.Tests/OutputFreshnessTests.cs` — заменить тесты удаляемого метода проверками сохраняемого IsFresh.
- `Docs/Export.md` — исправить fresh-skip, описание маркера и инварианты DWG.
- `Docs/BimPluginContract.md` — выделить DWG без fresh-skip в таблице команд.
- `WorkerBridge/AGENTS.md` — уточнить отсутствие fresh-skip только у DWG.

Риск: DWG будет открывать модель и занимать время при каждом запуске. XML-поля, outputFiles и выделение TEMP RVT не меняются. Старый файл маркера пока может лежать в папке; он игнорируется.

## Действия

1. Прочитайте корневой и модульные AGENTS.md перечисленных проектов.
2. Подтвердите вызовы поиском `IsFreshOutputAvailable`, `AreAllFresh`, `DwgCompleteMarkerPath` по всему репозиторию.
3. Выполните GitNexus impact для `IsFreshOutputAvailable`, `AreAllFresh` и `DwgExportProcessor.ExportCore` с привязкой к точным файлам.
4. Удалите блок `if (ExportType == ExportType.Dwg)` из `ExportRequest.IsFreshOutputAvailable`.
5. Удалите свойство `ExportRequest.DwgCompleteMarkerPath`.
6. Удалите `File.Delete(request.DwgCompleteMarkerPath)` из `DwgExportProcessor.ExportCore`.
7. Удалите `File.WriteAllText(request.DwgCompleteMarkerPath, string.Empty)` из `DwgExportProcessor.ExportCore`.
8. Удалите `OutputFreshness.AreAllFresh`.
9. Замените пять тестов `AreAllFresh*` тестами IsFresh по таблице ниже; сохраните существующий `IsFreshReturnsFalseWhenOutputIsMissing`.
10. Обновите перечисленные документы: DWG всегда экспортируется; маркера готовности нет; fresh-skip остальных форматов сохранён.
11. Выполните команды тестов и всех десяти сборок из README пакета.
12. Передайте diff проверяющему; после PASS основной агент запишет результат в progress.md.

## Тесты и DoD

Используйте существующие `WithTemp(Action<string> body)` и `WriteFile(string path, DateTime lastWriteUtc)` в `AutoDimensionModule.Tests/OutputFreshnessTests.cs`. Зафиксируйте один `now = DateTime.UtcNow` для каждого теста. MaxAge = 30 дней.

| Тест | Исходник | Выход | Ожидание IsFresh |
| --- | --- | --- | --- |
| `IsFreshReturnsTrueForNewerRecentOutput` | now − 2 дня | now − 1 час | true |
| `IsFreshReturnsFalseForOlderOutput` | now − 1 день | now − 2 дня | false |
| `IsFreshReturnsFalseForEqualWriteTimes` | now − 1 день | то же время | false |
| `IsFreshReturnsFalseForExpiredOutput` | now − 40 дней | now − 31 день | false |
| `IsFreshReturnsFalseWhenSourceIsMissing` | отсутствует | now − 1 час | false |

- Все тесты и десять сборок проходят.
- Поиск `DwgCompleteMarkerPath` и `AreAllFresh` в C# не даёт результатов.
- `FileOutputExtensions` для DWG возвращает пустой массив; IsFreshOutputAvailable возвращает false до проверки файлов.
- Метод IsFresh и ветки PDF/NWC/IFC/DATA сохраняют прежнее поведение.
- `ExportWorkerCommand.Prepare`, публичные сигнатуры и XML-контракты не изменены.

## Проверка в Revit

1. На тестовой модели с двумя печатными листами выполните Worker DWG по `TaskFile` из `Docs/BimPluginContract.md`. Ожидание: done и папка DWG.
2. Повторите то же задание без сохранения RVT. Ожидание: журнал содержит открытие RVT и `DWG start`, а не `Output already up-to-date`; время записи DWG обновилось.
3. Проверьте новую папку без старого маркера. Ожидание: `.rbf-dwg-export-complete` не создан.
4. Повторите Worker PDF с актуальным PDF. Ожидание: прежний fresh-skip работает.

## План субагентов

Передайте каждому полный текст этого тикета.

- Explorer: «Подтверди базу и вызовы в DrawingExportModule/Core/ExportRequest.cs, DrawingExportModule/Processors/DwgExportProcessor.cs, CommonUtils/FileSystem/OutputFreshness.cs, WorkerBridge/Commands/ExportWorkerCommand.cs и AutoDimensionModule.Tests/OutputFreshnessTests.cs. Выполни impact. Верни совпадения сигнатур, внешние вызовы и риск, до 15 строк. При несовпадении STOP».
- Implementer: «Выполни действия тикета 01 только в семи разрешённых файлах, перечисленных в полном тикете. Ты не один в кодовой базе: сохраняй чужие изменения. Верни изменённые сигнатуры, список файлов и результаты проверок, до 15 строк».
- Reviewer: «Проверь diff только семи файлов тикета 01 по DoD: DWG false, маркер удалён, остальные форматы сохранены, тесты и десять сборок подтверждены. Верни PASS либо FAIL с точными путями и строками, до 15 строк».

## Ограничения и STOP

Не выходите за разрешённые файлы. Не переименовывайте методы или файлы. Не добавляйте зависимости и форматирование вне изменённых строк. Не редактируйте sources/ и файлы пакета, кроме progress.md основным агентом.

STOP: сигнатура отсутствует; найден дополнительный потребитель удаляемого метода/свойства; код отличается от описания; корректный diff не собирается. Запишите факт и вывод команды в progress.md. Не придумывайте адаптацию. После двух неудачных циклов исправления остановитесь.

Вне задачи: очистка папки перед экспортом, контроль изменения источника, изменения других форматов и Revit API-настроек.
