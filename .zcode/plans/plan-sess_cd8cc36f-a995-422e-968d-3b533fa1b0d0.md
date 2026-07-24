# План: удалить RevitProcessWatchdog, заменить на global crash-handler

## Решение (по ответу пользователя)
- Полностью удалить `RevitProcessWatchdog` (класс, поле, все вызовы).
- Добавить глобальный обработчик необработанных исключений: при **любой** ошибке → залогировать сообщение → в headless убить процесс «аналогично watchdog» (`RevitFileHelper.CloseRevitApplication`).
- Интерактив НЕ убивается (пользователь работает в Revit) — только логирование.

## Ключевое обоснование
«Сообщение об ошибке → kill» для **ошибок команды** в headless уже работает в `WorkerCommandHandler.Execute` (catch строка 52 → `ResultFile.Failed` → `WriteSafe` строка 124 → `CloseRevitApplication` строка 67) и **не зависит от watchdog**. Глобальный обработчик нужен как страховка для ошибок, которые уходят за пределы этого catch: OOM/StackOverflow, фоновые потоки, unobserved Task'и. На зависание команды без исключения (прежняя функция watchdog) сознательно не восстанавливаем — по выбору пользователя.

---

## Изменения

### 1. УДАЛИТЬ `RevitUtils/Diagnostics/RevitProcessWatchdog.cs`
Весь файл. Папка `Diagnostics` после этого пуста — из VCS исчезнет (git не хранит пустые папки). `.csproj` править не нужно (SDK-style globbing).

### 2. `RevitBIMFusion/Application.cs` — убрать watchdog, добавить crash-handler
- Удалить `using RevitUtils.Diagnostics;` (строка 9), **добавить** `using RevitUtils.Helpers;` (для `RevitFileHelper`).
- Удалить поле `private RevitProcessWatchdog? _watchdog;` (строка 18).
- Удалить создание watchdog и комментарий о порядке Idling (строки 30–32).
- В `OnStartup` зарегистрировать `AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;` (рядом с существующей строкой 28).
- В `OnShutdown`: удалить `_watchdog?.Dispose();` (строка 71), добавить `AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;`.
- **Добавить** метод `OnUnhandledException`:
  ```csharp
  private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
  {
      try
      {
          ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();
          if (e.ExceptionObject is Exception ex)
              logger.LogCritical(ex, "Unhandled AppDomain exception; terminating={IsTerminating}", e.IsTerminating);
          else
              logger.LogCritical("Unhandled AppDomain exception (non-Exception); terminating={IsTerminating}", e.IsTerminating);
      }
      finally
      {
          LogManager.Shutdown();
          // Headless: убиваем процесс после записи сообщения — аналогично watchdog.
          // Интерактив: не убиваем (пользователь работает в Revit).
          if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
              RevitFileHelper.CloseRevitApplication(null);
      }
  }
  ```
- **Изменить** `LogUnobservedTaskException` (строки 75–94) — теперь тоже убивает в headless. Поведение: лог (включая не-Aggregate исключения) → `LogManager.Shutdown()` → если headless `CloseRevitApplication(null)`, иначе `args.SetObserved()` (как сейчас, чтобы не ронять интерактивный Revit).

### 3. `RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs` — убрать Suspend/Resume
- Удалить `using RevitUtils.Diagnostics;` (строка 5).
- Удалить комментарий про watchdog (строки 21–23).
- В `ExecuteExport` (строки 39–64) убрать `RevitProcessWatchdog.Current?.Suspend();` (45) и `try/finally` с `Resume` (62), оставив тело метода как есть:
  ```csharp
  ExportResult result = exportCoordinator.Export(uidoc, request);
  if (result.IsSuccess) { ... return ResultFile.Done(...); }
  logger.LogError("Export failed: {Message}", result.Message);
  return ResultFile.Failed(result.Message);
  ```

### 4. Документация (актуализация ссылок на watchdog)
- `Docs/BimPluginContract.md:202` — заменить строку таблицы про «5 минут без Idling / RevitProcessWatchdog» на «убийство процесса при необработанном исключении (AppDomain.UnhandledException / TaskScheduler.UnobservedTaskException), только в headless».
- `Docs/PerformanceReview.md` (строки 18, 53, 126–130) — обновить раздел 7: отметить, что `RevitProcessWatchdog` удалён и заменён глобальным crash-handler'ом (прежний threading-фикс более не применим).
- `RevitBIMFusion/AGENTS.md:90` — заменить описание: watchdog удалён, kill-on-error обеспечивается глобальными обработчиками в `Application`.
- `RevitUtils/AGENTS.md:176` — удалить строку про `RevitProcessWatchdog` из таблицы.

---

## Что НЕ меняется
- `WorkerCommandHandler.cs` — существующий путь «ошибка команды → ResultFile → kill» в headless **не трогается** (он уже корректен).
- `RevitFileHelper.CloseRevitApplication` — без изменений (общий примитив kill).
- `TestExportCommandHandler.cs`, `RibbonPanelBuilder.cs`, `RunWorkerCommand`, `CommandExecutionHelper` — без изменений.
- `TaskFilePathResolver` — без изменений (головная проверка headless).

## Замечание о расширении области (для согласования)
Я планирую изменить поведение **существующего** `LogUnobservedTaskException`: сейчас он всегда `SetObserved()` (не роняет процесс), а станет убивать в headless. Это согласуется с вашим «при **любой** ошибке → kill». Если хотите, чтобы unobserved-task-исключения и дальше НЕ убивали (т.е. kill только через новый `AppDomain.UnhandledException`) — скажите, и я оставлю `LogUnobservedTaskException` как есть.

## Верификация
- `/build-all-revit` — сборка на R19/R23/R26 (net47/net48/net8.0) после правок.
- Греп-проверка: после правок `RevitProcessWatchdog` / `_watchdog` / `.Suspend()` / `.Resume()` нигде не встречаются (кроме, возможно, истории git).
- Логика: в headless необработанное исключение/ unobsored-task → запись в лог + flush → `Process.Kill`; в интерактиве те же события → только запись в лог, Revit продолжает работу; ошибки команды в headless по-прежнему пишут ResultFile перед kill (существующий путь).