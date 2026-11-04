# 03 — Отклонять DWG при обнаружении изменения исходного RVT

ID: 03 · Статус: TODO · Зависит от: 02 · Приоритет: Important · Риск: medium.

База: `Yerkebulan777/RevitBIMFusion`, `master`, `0df753f35787d094b058ab8795f48722941eb92a`, затем выполненные тикеты 01 и 02.

## Контекст и зависимости

В `WorkerBridge/Services/TaskExecutor.cs` метод `public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest request, string temporaryRevitFilePath)` открывает `task.FilePath`, обрабатывает связи и сохраняет отсоединённую копию. Основной файл может измениться после открытия. Worker не должен объявлять такой результат успешным при обнаружении изменения.

Единственный прямой потребитель Execute — `WorkerBridge/Commands/ExportWorkerCommand.cs`, `ExportWorkerCommand.Prepare(UIApplication application, TaskFile task)`. Внутри Execute единственный вызов `private ResultFile ExecuteExport(UIDocument uidoc, string revitFilePath, ExportRequest request, IReadOnlyList<string> linkWarnings)`.

ExecuteExport получает `ExportResult` от `DrawingExportModule/Core/ExportCoordinator.cs`, `ExportCoordinator.Export(UIDocument uidoc, ExportRequest request)`, затем пишет `Export successful`/`Export failed` и вызывает `WorkerBridge/Services/ResultFileMapper.cs`, `ResultFileMapper.FromExport(ExportResult result, string revitFilePath, IReadOnlyList<string> linkWarnings)`. Проверку источника вставить до этого логирования и преобразования результата.

`WorkerBridge/Commands/WorkerCommandHandler.cs`, `WorkerCommandHandler.Execute(UIApplication application, string taskFilePath, out string message)` уже перехватывает обычные исключения prepared.Run и сохраняет TemporaryDirectoryPath. Не менять этот обработчик. Лента TaskExecutor не использует. GitNexus impact TaskExecutor.Execute: HIGH, поэтому новая проверка включается только для DWG.

## Разрешённые файлы

- Новый `CommonUtils/FileSystem/SourceFileStamp.cs` — чистая файловая проверка, без Revit.
- `WorkerBridge/Services/TaskExecutor.cs` — снимок и проверка источника только для DWG.
- Новый `AutoDimensionModule.Tests/SourceFileStampTests.cs` — тесты файловой проверки.
- `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` — один Compile Include нового helper.
- `Docs/Export.md` — описать проверку и её пределы.
- `WorkerBridge/AGENTS.md` — кратко указать проверку DWG в TaskExecutor.

Новый тип и файлы ниже — проектируемые, а не существующие. Перед созданием убедитесь, что имена не заняты. Новых зависимостей нет; record уже используется в net47/net48 через PolySharp.

## Действия

1. Прочитайте корневой, WorkerBridge/AGENTS.md и CommonUtils/AGENTS.md.
2. Подтвердите указанные сигнатуры и единственный вызов ExecuteExport.
3. Выполните GitNexus impact TaskExecutor.Execute и TaskExecutor.ExecuteExport с точным файлом.
4. Создайте в пространстве имён `CommonUtils.FileSystem` тип `public sealed record SourceFileStamp(long Length, DateTime LastWriteTimeUtc)`.
5. Добавьте `public static SourceFileStamp Capture(string path)`: создайте новый FileInfo и прочитайте Length и LastWriteTimeUtc; ошибку доступа/отсутствия не скрывайте.
6. Добавьте `public bool IsCurrent(string path)`: сравните этот record с новым Capture(path); верните false при IOException или UnauthorizedAccessException.
7. Добавьте тесты SourceFileStamp по таблице ниже.
8. Добавьте в csproj тестов `<Compile Include="..\CommonUtils\FileSystem\SourceFileStamp.cs" Link="CommonUtils\SourceFileStamp.cs" />`.
9. В TaskExecutor.Execute перед OpenAndActivateDocument создайте `SourceFileStamp? sourceStamp`: Capture(task.FilePath) только при `request.ExportType == ExportType.Dwg`, иначе null.
10. Передайте sourceStamp в единственный вызов ExecuteExport.
11. Измените приватную сигнатуру на `private ResultFile ExecuteExport(UIDocument uidoc, string revitFilePath, ExportRequest request, IReadOnlyList<string> linkWarnings, SourceFileStamp? sourceStamp)`.
12. Сразу после получения ExportResult проверьте `sourceStamp.IsCurrent(revitFilePath)` только если result.IsSuccess и sourceStamp не null.
13. При false вызовите `FileCleaner.TryDeleteDirectory(result.OutputPath, logger)` для очистки уже созданной папки DWG.
14. Замените result на `ExportResult.Failure` с текстом `Исходный RVT изменился или стал недоступен во время экспорта DWG. Повторите задание.`; добавьте результат очистки: `Итоговая папка DWG удалена.` либо `Не удалось полностью удалить итоговую папку DWG. Подробности в журнале.`.
15. Сохраните существующее логирование и ResultFileMapper после этой проверки; они должны видеть уже заменённый result.
16. Добавьте к Capture короткий комментарий `shortcut: compares size and timestamp only; use a content snapshot if metadata-preserving replacements must be detected`.
17. Обновите два документа: основной RVT проверяется по размеру и времени; изменение/недоступность даёт failed; внешние связи во время запуска не отслеживаются.
18. Выполните тесты и все десять сборок из README пакета; передайте diff проверяющему.

При исходном result.IsSuccess == false сохраните исходную ошибку; повторная проверка и дополнительная очистка не нужны. При ошибке Capture до открытия модель не открывается; существующий WorkerCommandHandler записывает failed. Не создавайте папку через request.ExportDirectory ради аварийной очистки: используйте result.OutputPath успешного процессора.

## Тесты и DoD

В `AutoDimensionModule.Tests/SourceFileStampTests.cs` создавайте отдельную временную папку на тест и удаляйте её в finally. Без Revit-ссылок и Thread.Sleep. Время меняйте явно через File.SetLastWriteTimeUtc; после назначения времени делайте Capture.

| Тест | Действия после Capture | Ожидание |
| --- | --- | --- |
| `IsCurrentReturnsTrueForUnchangedFile` | нет изменений | true |
| `IsCurrentReturnsFalseWhenLengthChanges` | заменить содержимое строкой другой длины, восстановить исходное время | false |
| `IsCurrentReturnsFalseWhenWriteTimeChanges` | сохранить длину, прибавить к исходному времени 2 минуты | false |
| `IsCurrentReturnsFalseWhenFileIsDeleted` | удалить файл | false |
| `CaptureThrowsWhenFileIsMissing` | Capture несуществующего пути | IOException или производный тип |

- Все пять тестов и десять сборок проходят.
- Публичная сигнатура TaskExecutor.Execute и XML-контракт не изменены.
- Для PDF/NWC/IFC/DATA нет Capture, IsCurrent или новой очистки.
- Для DWG снимок снят до открытия исходника, а сравнение выполнено до итогового `Export successful`.
- При несовпадении ResultFile.Status = Failed, OutputFiles пуст; TemporaryDirectoryPath сохраняет существующее поведение WorkerCommandHandler.
- Отказ удаления результата не превращает failed в done.
- Revit API выполняется в прежнем контексте, без новых транзакций и потоков.

## Проверка в Revit

1. Возьмите локальную копию RVT и запустите Worker DWG под отладчиком.
2. Остановитесь в TaskExecutor.ExecuteExport перед `exportCoordinator.Export`. Ожидание: sourceStamp уже не null, модель открыта.
3. Из отдельного PowerShell измените только время тестового исходника: `[System.IO.File]::SetLastWriteTimeUtc($testRvtPath, [DateTime]::UtcNow.AddMinutes(2))`, где testRvtPath — полный путь к копии. Продолжите экспорт.
4. Ожидание: после записи DWG Worker возвращает failed с указанным текстом; папка удалена либо отказ удаления явно указан; итогового `Export successful` нет. Внутренний `DWG done` процессора сам по себе не является статусом Worker.
5. Без дальнейших изменений повторите задание. Ожидание: done. Контроль сравнивает два снимка, а не время с текущими часами.
6. Повторите без изменения RVT. Ожидание: обычный успешный DWG, без ложной ошибки источника.

## План субагентов

Передайте каждому полный текст этого тикета.

- Explorer: «Проверь WorkerBridge/Services/TaskExecutor.cs, WorkerBridge/Commands/ExportWorkerCommand.cs, WorkerBridge/Commands/WorkerCommandHandler.cs, WorkerBridge/Services/ResultFileMapper.cs и AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj. Подтверди сигнатуры, обработку исключений, Compile Include и impact. Проверь отсутствие CommonUtils/FileSystem/SourceFileStamp.cs и AutoDimensionModule.Tests/SourceFileStampTests.cs. Верни до 15 строк; drift — STOP».
- Implementer: «Выполни тикет 03 только в шести разрешённых файлах полного тикета. Новый CommonUtils/FileSystem/SourceFileStamp.cs держи независимым от Revit; интеграция только в WorkerBridge/Services/TaskExecutor.cs. Ты не один в кодовой базе: сохраняй чужие изменения. Верни сигнатуры, результаты пяти тестов и сборок, до 15 строк».
- Reviewer: «Проверь diff шести файлов тикета 03 по DoD. Особое внимание: Capture до открытия, сравнение до итогового success, очистка через result.OutputPath, ошибки не затираются, другие форматы не меняются. Верни PASS/FAIL с путями и строками, до 15 строк».

## Ограничения и STOP

Не менять остальные файлы, имена существующих публичных методов, зависимости или постороннее форматирование. Не менять WorkerCommandHandler, ResultFileMapper, XML/XSD или ленту. Не редактировать sources/.

STOP: существующая сигнатура не найдена; появились другие вызовы ExecuteExport; новое имя занято; логика отличается от тикета; корректный diff не собирается. Записать факт в progress.md; не импровизировать. Максимум два цикла исправления после FAIL.

Вне задачи: хеширование больших RVT, блокировка исходника, изменение размера/времени обратно, подмена с теми же метаданными, согласованный снимок внешних связей, атомарная публикация и автоматический повтор задания. Проверка не гарантирует отсутствие изменения после последнего сравнения.
