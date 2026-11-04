# 02 — Удалять прежний комплект перед записью DWG

ID: 02 · Статус: TODO · Зависит от: 01 · Приоритет: Critical · Риск: medium.

Редакция после Thermos: защита пути обязательна до начальной и аварийной очистки.

База: `Yerkebulan777/RevitBIMFusion`, `master`, `0df753f35787d094b058ab8795f48722941eb92a`, затем выполненный тикет 01.

## Контекст и зависимости

`DrawingExportModule/Processors/DwgExportProcessor.cs`, `private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, string sectionName)` удаляет только файл текущего листа. После переименования/удаления листа прежние DWG остаются в результате. Нужно очистить всю папку модели один раз перед первым листом.

`DrawingExportModule/Processors/SheetProcessorBase.cs`, `public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)` создаёт папку и собирает валидные листы. Только при непустом списке вызывает `protected override ExportResult ExportCore(UIDocument uidoc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)` в DwgExportProcessor. Значит к входу в ExportCore папка уже существует. Предварительные ошибки до ExportCore не должны удалять прошлую выдачу.

В `DrawingExportModule/Core/ExportRequest.cs` свойство `public string ExportDirectory` создаёт папку через приватное свойство `private string ExportDirectoryPath`. Сейчас DWG-путь вычисляется как Path.Combine(exportPath, RevitFileName). В `CommonUtils/Helpers/StringHelper.cs` метод `public static string TrimUserNameSuffix(this string fileName, string? userName)` допускает пустой результат: `_user.rvt` при Username=user превращается в пустое имя. Тогда итоговый путь совпадает с общим `02_DWG`. Поэтому путь должен проверяться в ExportDirectoryPath до Directory.CreateDirectory, входа в ExportCore и любой очистки.

Из ExportCore вызывается `SheetExportService.ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)` в `DrawingExportModule/Services/SheetExportService.cs`. Ошибка листа останавливает пакет. Существующий catch процессора и `FileCleaner.TryDeleteDirectory(string directory, ILogger logger)` удаляют частичный результат. Проверка пути внутри этого try недостаточна: catch затем выполнит аварийное удаление опасного пути.

Одинаковый процессор используется лентой и Worker. Очистка нужна в обоих режимах. `FileCleaner.TryDeleteDirectory` — best-effort; не использовать его результат как разрешение продолжать после неудачной начальной очистки.

## Разрешённые файлы

- `DrawingExportModule/Processors/DwgExportProcessor.cs` — начальная очистка внутри ExportCore.
- `DrawingExportModule/Core/ExportRequest.cs` — проверенный путь только для DWG.
- Новый `DrawingExportModule/Infrastructure/DwgOutputPath.cs` — чистое вычисление и проверка пути, без Revit.
- Новый `AutoDimensionModule.Tests/DwgOutputPathTests.cs` — негативные и положительные проверки пути.
- `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` — один Compile Include нового файла.
- `Docs/Export.md` — документировать удаление старого комплекта перед записью.
- `DrawingExportModule/AGENTS.md` — кратко уточнить порядок очистки DWG.

Новые файл и тип ниже проектируются этим тикетом. Если имя занято, STOP. Отдельная чистая функция нужна для проверки опасных имён без Revit и без фактического удаления файлов.

Побочный эффект: старая выдача исчезает до создания новой и не восстанавливается при ошибке. Папка должна содержать только результаты экспорта этой модели. Не удалять соседние папки, исходный RVT или общий `02_DWG`.

## Действия

1. Прочитайте корневой и DrawingExportModule/AGENTS.md.
2. Подтвердите цепочку `ExportCoordinator.Export` → `SheetProcessorBase.Execute` → `DwgExportProcessor.ExportCore` по указанным файлам.
3. Выполните GitNexus impact для ExportCore и ExportRequest.ExportDirectoryPath с точными файлами.
4. Создайте в пространстве имён `DrawingExportModule.Infrastructure` класс `public static class DwgOutputPath` с методом `public static string Resolve(string parentDirectory, string revitFileName)` по контракту ниже.
5. Добавьте DwgOutputPathTests по таблице ниже.
6. Добавьте в csproj тестов `<Compile Include="..\DrawingExportModule\Infrastructure\DwgOutputPath.cs" Link="DrawingExportModule\DwgOutputPath.cs" />`.
7. Замените только DWG-ветку возврата ExportRequest.ExportDirectoryPath: вместо Path.Combine(exportPath, RevitFileName) вызывайте DwgOutputPath.Resolve(exportPath, RevitFileName); добавьте нужный using.
8. Сохраните порядок: request.ExportDirectory вычисляется до существующего try ExportCore. Не перехватывайте ошибку проверки пути внутри блока, после которого вызывается аварийное удаление.
9. Внутри существующего try ExportCore, до ExportSheets, удалите только проверенный `exportDir` через `Directory.Delete(exportDir, recursive: true)`.
10. Сразу после удаления создайте `exportDir` через `Directory.CreateDirectory(exportDir)`.
11. Сохраните существующий catch и обработку неуспешного пакета: исключение начальной очистки тоже должно привести к Failure, без запуска ExportSheets.
12. Сохраните финальный `FileCleaner.TryDeleteDirectory(exportDir, logger)` только для пути, успешно прошедшего Resolve.
13. Обновите два документа: путь проверяется до создания и очистки; начальная очистка — после проверки листов; отказ очистки — ошибка; старая выдача не восстанавливается.
14. Выполните тесты и все десять сборок по README пакета.
15. Выполните ручные проверки ниже на копии модели; передайте diff проверяющему.

Не выделять сервис удаления и не менять общий FileCleaner. Не переносить DWG/изображения через TEMP: изображения сохраняют абсолютные ссылки на постоянную папку.

## Контракт DwgOutputPath.Resolve

parentDirectory — уже вычисленный exportPath, то есть `{Base}/02_DWG/{relative}`. Resolve не создаёт, не читает и не удаляет каталоги.

1. Отклоните revitFileName через ArgumentException, если оно пустое/пробельное, равно `.` или `..`, содержит любой Path.GetInvalidFileNameChars(), заканчивается точкой или пробелом.
2. Нормализуйте parentDirectory через Path.GetFullPath.
3. Вычислите candidate через Path.GetFullPath(Path.Combine(parentDirectory, revitFileName)).
4. Сравните нормализованные candidate и parentDirectory без завершающих разделителей через StringComparison.OrdinalIgnoreCase; равенство запрещено.
5. Сравните нормализованный Directory.GetParent(candidate).FullName с parentDirectory тем же способом; null или несовпадение запрещены через ArgumentException.
6. Верните candidate только после всех проверок. Исключения нормализации не скрывайте.

Используйте TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) только для сравнения. Не используйте StartsWith без границы сегмента и не меняйте TrimUserNameSuffix. Эти проверки действуют при каждом запуске плагина; STOP исполнителю их не заменяет. Проверка не разрешает гонки с заменой каталогов или параллельным экспортом.

## Автоматические проверки пути

Тесты `AutoDimensionModule.Tests/DwgOutputPathTests.cs` запускаются без Revit. Не выполняйте Directory.Delete и не создавайте файлы. Для фиктивного родителя используйте Path.Combine(Path.GetTempPath(), "RBF-Dwg-Checks", "02_DWG"); проверки, зависящие от Windows-разделителей и запрещённых символов, запускайте на Windows, остальные — на любой ОС.

| Случай Resolve | Ожидание |
| --- | --- |
| Имя `model`, родитель без/с завершающим разделителем | Полный путь непосредственного потомка model |
| Имя `Модель 1` | Полный путь с сохранённым именем |
| Имя `""`, `" "`, `.`, `..` | ArgumentException |
| Имя `model.`, `model ` | ArgumentException |
| Имя с символом из Path.GetInvalidFileNameChars() | ArgumentException |
| Имя `../neighbor` или `..\\neighbor` на Windows | ArgumentException |
| Абсолютный путь к соседнему каталогу вместо имени на Windows | ArgumentException |

В отдельном регрессионном тесте получите имя вызовом `"_user".TrimUserNameSuffix("user")` и передайте Resolve. Ожидание: ArgumentException, а не путь общего 02_DWG. StringHelper.cs уже подключён в проект тестов.

## DoD

- На пути полного успеха очистка происходит ровно один раз перед циклом листов.
- DWG-путь вычисляется через DwgOutputPath.Resolve до создания каталога и входа в блок аварийной очистки. При недопустимом имени ни Directory.Delete, ни FileCleaner.TryDeleteDirectory не вызываются.
- Начальная и аварийная очистка получают только проверенный локальный exportDir. Общий 02_DWG и его родитель никогда не являются целью удаления.
- Все автоматические проверки пути проходят; PDF/NWC/IFC/DATA не используют Resolve и сохраняют прежние пути.
- Если Directory.Delete или Directory.CreateDirectory выбросили исключение, ExportSheets не вызывается и результат не Success.
- Сохранились `doc.Export`, `FileValidator.VerifyFileWithRetry`, настройки `_defaultDwgOptions`, остановка на первой ошибке и финальная аварийная очистка.
- Нет нового кода очистки внутри TryExportSingleSheet; существующее удаление expectedFile можно оставить.
- Тесты и десять сборок проходят. Сценарии ниже обязательны; автоматические тесты без Revit не заменяют их.

## Проверка в Revit

1. На копии модели с листами 1 и 2 выполните DWG. Ожидание: оба файла созданы.
2. Переименуйте лист 1 и удалите лист 2; сохраните модель. Повторите DWG. Ожидание: есть файл нового имени листа 1, нет прежнего имени и файла листа 2. Соседняя папка другой модели не изменена.
3. Создайте в итоговой папке `lock-probe.bin`. Удерживайте его открытым с FileShare.None в отдельном PowerShell; задайте `$probePath` абсолютным путём только к этому тестовому файлу:

```powershell
$probeStream = [System.IO.File]::Open($probePath, 'Open', 'ReadWrite', 'None')
try { Read-Host 'Нажмите Enter после проверки экспорта' }
finally { $probeStream.Dispose() }
```

4. Пока файл занят, повторите DWG. Ожидание: failed/сообщение ошибки очистки; `doc.Export` не начат; возможные неудалённые файлы не объявлены готовыми. Освободите файл и повторите. Ожидание: полный успех.
5. На листе с растровым изображением откройте новый DWG в доступном CAD-просмотрщике. Ожидание: изображение видно; ссылка ведёт в итоговую папку, не в TEMP.
6. На отдельной тестовой структуре сохраните копию RVT как `_<текущее Application.Username>.rvt`. Если имя пользователя нельзя использовать в имени файла, воспроизведите пустое имя в Resolve через отладчик до проверки. В соседней папке модели положите keep.txt.
7. Запустите DWG лентой и Worker. Ожидание: ошибка недопустимого пути, экспорт не начат, keep.txt и все прежние папки сохранены. Точками останова подтвердите отсутствие вызовов начального Directory.Delete и аварийного FileCleaner.TryDeleteDirectory.

## План субагентов

Передайте каждому полный текст этого тикета.

- Explorer: «Проверь DrawingExportModule/Processors/DwgExportProcessor.cs, DrawingExportModule/Processors/SheetProcessorBase.cs, DrawingExportModule/Core/ExportRequest.cs, CommonUtils/Helpers/StringHelper.cs, CommonUtils/FileSystem/FileCleaner.cs и AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj. Подтверди путь до try, пустое имя после TrimUserNameSuffix, отсутствие DrawingExportModule/Infrastructure/DwgOutputPath.cs и AutoDimensionModule.Tests/DwgOutputPathTests.cs. Верни сигнатуры и impact, до 15 строк; drift — STOP».
- Implementer: «Выполни тикет 02 только в семи разрешённых файлах полного тикета. Добавь DrawingExportModule/Infrastructure/DwgOutputPath.cs и AutoDimensionModule.Tests/DwgOutputPathTests.cs; интегрируй проверку в DrawingExportModule/Core/ExportRequest.cs до создания папки. Ты не один в кодовой базе: сохраняй чужие правки. Верни краткий diff-отчёт и проверки».
- Reviewer: «Проверь семь разрешённых файлов тикета 02. Подтверди runtime-защиту начального и аварийного удаления, негативный тест пустого имени, проверку непосредственного потомка, неизменность других форматов и запрет Success при отказе очистки. Проверь результаты сборок и ручных сценариев. Верни PASS/FAIL с путями и строками, до 15 строк».

## Ограничения и STOP

Не менять файлы вне списка, имена, зависимости и форматирование соседнего кода. Не править источники зеркала sources/. Не добавлять фоновые потоки, новые Transaction, ExternalEvent, повторный цикл экспорта или блокировку чужих процессов.

STOP: сигнатура не найдена; новое имя занято; папка не создаётся до ExportCore; её путь не совпадает с `{Base}/02_DWG/{relative}/{RevitFileName}/`; обнаружен другой владелец папки; код не соответствует описанию; корректный diff не собирается. Записать в progress.md, не импровизировать. Максимум два цикла исправления после FAIL. Недопустимое имя модели во время работы — ожидаемый отказ плагина по Resolve, а не повод убрать проверку.

Вне задачи: атомарная публикация, сохранение старой выдачи, параллельный экспорт в ту же папку, проверка изменения источника, смена настроек DWG.
