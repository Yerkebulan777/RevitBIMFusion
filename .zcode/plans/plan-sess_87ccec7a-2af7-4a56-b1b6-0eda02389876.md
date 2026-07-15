## Контекст

В проекте одна команда `WorkerCommand` → `WorkerCommandHandler`. Тип операции (PDF/DWG/NWC/IFC/DATA) определяется полем `commandText` во входном XML task-файле, а `.rvt` открывается самим плагином по `task.FilePath`. У `WorkerCommandHandler` есть публичный метод `Execute(UIApplication, string taskFilePath, bool isHeadless, out message)`, который делает всё: парсит XML, проверяет «свежесть» результата, открывает `.rvt`, экспортирует, пишет ResultFile.

**Вывод:** существующий алгоритм трогать НЕ нужно. Тестовым кнопкам достаточно сгенерировать временный task-файл с выбранным `.rvt` и кодом команды и передать его в этот метод.

`commandText` парсится через `Enum.TryParse(task.CommandText, ignoreCase: true, out ExportType)` → в XML записывается имя enum: `Pdf`, `Dwg`, `Nwc`, `Data`, `Ifc`.

## Решение

**5 кнопок** (PDF/DWG/NWC/IFC/DATA) в существующей панели «Commands». Каждая → диалог выбора `.rvt` → генерация временного task-файла → запуск через существующий `WorkerCommandHandler.Execute(application, taskFilePath, isHeadless:false, ...)`.

Минимум бойлерплейта: один параметризованный хендлер + 5 тонких классов-команд.

## Изменения (4 файла, без правок существующего алгоритма)

### 1. НОВЫЙ `RevitBIMFusion/Commands/Dispatched/TestExportCommands.cs`
Один файл содержит:
- **`TestExportCommand<TMarker>`** — обобщённый базовый класс-команда:
  ```csharp
  [Transaction(TransactionMode.Manual)]
  [Regeneration(RegenerationOption.Manual)]
  public abstract class TestExportCommand<TMarker> : RevitApplicationCommand<TestExportCommandHandler<TMarker>> where TMarker : IExportTypeMarker { }
  ```
- **Интерфейс-маркер** `IExportTypeMarker { ExportType Type { get; } }` + 5 структур-маркеров: `PdfMarker`, `DwgMarker`, `NwcMarker`, `IfcMarker`, `DataMarker`.
- **5 seal-классов** (по аналогии с `WorkerCommand` — одна строка каждый):
  ```csharp
  public sealed class TestPdfCommand   : TestExportCommand<PdfMarker> { }
  public sealed class TestDwgCommand   : TestExportCommand<DwgMarker> { }
  public sealed class TestNwcCommand   : TestExportCommand<NwcMarker> { }
  public sealed class TestIfcCommand   : TestExportCommand<IfcMarker> { }
  public sealed class TestDataCommand  : TestExportCommand<DataMarker> { }
  ```

### 2. НОВЫЙ `WorkerBridge/Commands/TestExportCommandHandler.cs`
Параметризованный хендлер (живёт в `WorkerBridge`, рядом с `WorkerCommandHandler`, т.к. использует `TaskFile`/`TaskFileParser`/`WorkerCommandHandler`):

```csharp
public sealed class TestExportCommandHandler<TMarker>(
        WorkerCommandHandler worker, ILogger<TestExportCommandHandler<TMarker>> logger)
    : IApplicationCommandHandler where TMarker : IExportTypeMarker
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        // 1. Диалог выбора .rvt (OpenFileDialog, фильтр "Revit Files (*.rvt)|*.rvt")
        // 2. Если отмена → Result.Cancelled
        // 3. Генерация временного task-файла (TaskFileBuilder.Build(path, ExportType))
        //    в %TEMP% с уникальным именем, ResultFilePath — рядом (тоже во %TEMP%)
        // 4. return worker.Execute(commandData.Application, taskFilePath, isHeadless: false, out message)
    }
}
```
Получает `WorkerCommandHandler` через DI (уже зарегистрирован в `AppServices`) — переиспользует его целиком.

### 3. НОВЫЙ `WorkerBridge/Services/TaskFileBuilder.cs`
Утилита генерации XML task-файла (не затрагивает существующий парсер):

```csharp
public static class TaskFileBuilder
{
    public static string Build(string revitFilePath, ExportType exportType)
    {
        // Возвращает путь к созданному XML во %TEMP%:
        //   <commandText>Pdf</commandText>          // = exportType.ToString()
        //   <filePath>...</filePath>                 // выбранный .rvt
        //   <commandId>0</commandId>
        //   <resultFilePath>...</resultFilePath>     // путь для ResultFile (TEMP)
    }
}
```
Использует `XDocument` — формат соответствует тому, что читает `TaskFileParser`.

### 4. ПРАВКА `RevitBIMFusion/Infrastructure/AppServices.cs`
Расширить `ResolveHandlerType` (строка 76) — сейчас она жёстко возвращает `WorkerCommandHandler`. Добавить switch по типу:

```csharp
private static object ResolveHandlerType(Type type)
{
    if (type == typeof(WorkerCommandHandler))
        return new WorkerCommandHandler(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>());

    // Тестовые хендлеры: 5 вариантов — каждый оборачивает WorkerCommandHandler
    WorkerCommandHandler worker = new(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>());
    ILoggerFactory f = LoggerFactory;

    return type switch
    {
        _ when type == typeof(TestExportCommandHandler<PdfMarker>)  => new TestExportCommandHandler<PdfMarker>(worker, f.CreateLogger<TestExportCommandHandler<PdfMarker>>()),
        _ when type == typeof(TestExportCommandHandler<DwgMarker>)  => new TestExportCommandHandler<DwgMarker>(worker, f.CreateLogger<...>()),
        _ when type == typeof(TestExportCommandHandler<NwcMarker>)  => ...,
        _ when type == typeof(TestExportCommandHandler<IfcMarker>)  => ...,
        _ when type == typeof(TestExportCommandHandler<DataMarker>) => ...,
        _ => throw new InvalidOperationException($"Unknown handler type: {type}")
    };
}
```

### 5. ПРАВКА `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`
Добавить 5 кнопок в существующую панель после кнопки Worker (переиспользуют `WorkerAvailability` и существующие иконки `RibbonIcon16/32.png`):

```csharp
AddTestButton(panel, assemblyLocation, "Test PDF",  typeof(TestPdfCommand),  "Export selected RVT to PDF (test).");
AddTestButton(panel, assemblyLocation, "Test DWG",  typeof(TestDwgCommand),  "Export selected RVT to DWG (test).");
AddTestButton(panel, assemblyLocation, "Test NWC",  typeof(TestNwcCommand),  "Export selected RVT to NWC (test).");
AddTestButton(panel, assemblyLocation, "Test IFC",  typeof(TestIfcCommand),  "Export selected RVT to IFC (test).");
AddTestButton(panel, assemblyLocation, "Test DATA", typeof(TestDataCommand), "Export selected RVT to DATA (test).");
```
`AddTestButton` — приватный хелпер в том же классе (4 строки: PushButtonData + LargeImage/ItemImage).

## Что НЕ меняется
- `WorkerCommandHandler` (используется как есть, через публичный `Execute`).
- `TaskExecutor`, `ExportCoordinator`, все 5 процессоров.
- `TaskFileParser`, `TaskFilePathResolver`, контракт XML.
- `WorkerCommand`, `Application.cs`.
- Головной флоу (кнопка `Worker`, headless-запуск через env-переменную).

## Поток тестовой кнопки
1. Пользователь жмёт «Test PDF» → Revit вызывает `TestPdfCommand.Execute` → `RevitApplicationCommand` резолвит `TestExportCommandHandler<PdfMarker>`.
2. Хендлер показывает `OpenFileDialog` (.rvt) → пользователь выбирает файл.
3. `TaskFileBuilder.Build(path, Pdf)` пишет временный task-XML в `%TEMP%`.
4. `worker.Execute(application, taskFilePath, isHeadless:false, ...)` — **тот же путь, что и у боевой кнопки**: парсит XML → `CheckFreshResult` → `executor.Execute` (открывает .rvt, экспортирует) → пишет ResultFile.
5. `isHeadless:false` → Revit НЕ закрывается, документ остаётся открытым. Временные task/result файлы можно очистить в конце.

## Проверка
- `/build-all-revit` — сборка под net47/net48/net8.0 (R19/R23/R26) после правок.
- Ручной тест: клик «Test PDF» → выбор `.rvt` → экспорт идёт в стандартную папку (`03_PDF` рядом с файлом) — идентично боевой кнопке.

## Замечания / риски
- Использование generic-команд (`TestExportCommand<TMarker>`) — стандартный приём; `RevitApplicationCommand<THandler>` уже обобщённый, проблем с рефлексией нет (каждый seal-класс имеет конкретный закрытый тип).
- `OpenFileDialog` из `Microsoft.Win32` (как в `TaskFilePathResolver`) — WPF-зависимость уже присутствует, доп. ссылок не нужно.
- Временные task-файлы в `%TEMP%` не конфликтуют с боевым флоу (боевой идёт через env-переменную/диалог XML).