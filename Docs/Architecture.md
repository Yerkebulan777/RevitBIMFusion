# Architecture

## Структура решения

```
RevitBIMFusion.sln
├── RevitBIMFusion/          # Host: точка входа, DI, риббон, диспетчеры команд
├── CommonUtils/             # Infrastructure: хостинг, файловые утилиты
├── RevitUtils/              # Infrastructure: команды (RevitCommand, ICommandHandler) + хелперы Revit API
├── ExportModule/            # Module (feature): экспорт PDF/DWG/NWC
└── WorkerBridge/            # Bridge (adapter): принимает задачи через JSON-контракт (TaskFile/ResultFile)
```

> **Структура плоская** (все 5 проектов в корне `.sln`) — это сознательный выбор для проекта такого размера. Категоризация (Host / Module / Bridge / Infrastructure) — **концептуальная**, не отражена в путях. Если в будущем появится второй bridge (REST API, MS Teams) или 3+ feature-модуля, имеет смысл ввести `Bridges/` и `Modules/` подпапки — см. [ROADMAP.md → M3 Coding Standards](../ROADMAP.md).

## Категории проектов

| Категория | Проект в решении | Назначение | Признаки |
|---|---|---|---|
| **Host** | `RevitBIMFusion/` | Точка входа AddIn, DI-корень, риббон, dispatched commands. Один в решении. | Реализует `IExternalApplication` (`Application.cs`). Содержит `ServiceCollectionBuilder.Build()`. |
| **Module** (feature) | `ExportModule/` | Пользовательская фича. Делает что-то полезное **в Revit**. | Имеет кнопку(и) на риббоне. Имеет handler(ы), реализующие `ICommandHandler`. Фича = «X в Revit». |
| **Bridge** (adapter) | `WorkerBridge/` | Адаптер к внешней системе через контракт `TaskFile`/`ResultFile`. | Имеет кнопку на риббоне, но фича — **не** «сделать X в Revit», а «принять задачу от внешней системы и выполнить её». Реализует transport-протокол, а не Revit-операцию. |
| **Infrastructure** | `CommonUtils/`, `RevitUtils/` | Stateless хелперы и примитивы. `CommonUtils` — хостинг, файловые утилиты; `RevitUtils` — команды (`RevitCommand`, `ICommandHandler`) + Revit API хелперы. Используются другими проектами. | **Не имеют** собственных dispatched commands. Не имеют собственных кнопок. |

> **Терминологическая оговорка:** «Module» в `XxxModule.RegisterServices(IServiceCollection)` относится к **DI-регистрации** (статический метод для регистрации сервисов), а **не** к архитектурной категории «feature module». `WorkerBridgeModule` — это DI-класс в **bridge**-проекте. `ExportModuleModule` — это DI-класс в **feature-module**-проекте. Переименование этих классов (например, `WorkerBridgeRegistrator`, `ExportModuleRegistrator`) — отдельный рефакторинг, не закрытый этой правкой.

## Явная DI-регистрация (все модули)

Все сервисы регистрируются явно в статических методах `XxxModule.RegisterServices(IServiceCollection)`.
Scrutor **не используется** — при аудите выяснилось, что convention-based auto-registration
не находил ни одного регистрируемого класса (все совпадения оказались static-классами
или неиспользуемыми атрибутами).

Явная регистрация:
- `ExportModuleModule.RegisterServices` — процессоры (`IExportProcessor`), координатор, 3 хендлера
- `WorkerBridgeModule.RegisterServices` — `WorkerCommandHandler`
- `ServiceCollectionBuilder.Build()` — `IBimTaskExecutor, BimTaskExecutor`, Serilog

---

## Целевые фреймворки

| Revit | Framework | Конфигурация | Define |
|-------|-----------|-------------|--------|
| 2019 | .NET Framework 4.7 | R19 | `REVIT2019` |
| 2023 | .NET Framework 4.8 | R23 | `REVIT2023` |
| 2024 | .NET Framework 4.8 | R24 | `REVIT2024` |
| 2025 | .NET 8.0-windows | R25 | `REVIT2025` |
| 2026 | .NET 8.0-windows | R26 | `REVIT2026` |

Весь код обязан компилироваться на **всех 3 ключевых платформах**: .NET Framework 4.7 (R19), .NET Framework 4.8 (R23), .NET 8.0-windows (R26). `#if NET5_0_OR_GREATER` — только когда API платформ реально различаются.

**Проверка перед каждым PR:**
```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

> Команды сборки, конфигурации и правила кросс-платформенного кода — [`CLAUDE.md`](../CLAUDE.md).

## CI/CD

GitHub Actions workflow: `.github/workflows/build.yml`

- Триггер: `push` / `pull_request` на ветки `main`, `master`
- Matrix: `Debug.R19` | `Debug.R23` | `Debug.R26` — три параллельных job на `windows-latest`
- Restore: `dotnet restore -p:Configuration=<cfg>` (конфигурация-специфично, без `--locked-mode`)
- Build: `dotnet build -c <cfg> --no-restore -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`
- NuGet кеш per-configuration (ключ включает `${{ matrix.configuration }}`)

> **Почему без `--locked-mode`:** `packages.lock.json` в каждом проекте содержит ровно одну TFM-секцию (ту, что была при последнем `dotnet restore`). `--locked-mode` требует точного совпадения TFM — в matrix-режиме это невозможно без отдельного lock-файла на каждую конфигурацию. Lock-файлы коммитятся как справочник зависимостей, но не как строгий enforcement в CI.

---

## Поток запуска

```
Revit загружает AddIn
  └─ Application.OnStartup()
       ├─ ServiceCollectionBuilder.Build()   → IServiceProvider → ServiceProviderHost.Services
       └─ RibbonPanelBuilder.Create()        → кнопки риббона + AvailabilityController
```

---

## Паттерн команды

Каждая команда состоит из двух классов:

### 1. Dispatched Command (в `RevitBIMFusion/Commands/Dispatched/`)
```csharp
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : RevitCommand<MyHandler>;
```
- Это точка входа Revit API
- Декоратор `[CommandBehavior]` задаёт Transaction + Regeneration режимы
- `RevitCommand<THandler>` создаёт DI scope, резолвит хендлер, передаёт `CommandContext`

### 2. Command Handler (в папке модуля)
```csharp
public sealed class MyHandler(ILogger<MyHandler> logger, MyService service) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // context.Document, context.UiDocument, context.ActiveView, context.Selection
        message = "Success";
        return Result.Succeeded;
    }
}
```
- Вся бизнес-логика здесь
- Зависимости через constructor injection
- НЕТ async/await — команды выполняются на UI-потоке Revit

---

## Модульная система

Каждый модуль — отдельный C# проект:

```csharp
public static class YourModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<YourHandler>();
        services.AddTransient<YourService>();
    }
}
```

Модули регистрируются в `ServiceCollectionBuilder.Build()` в проекте `RevitBIMFusion`.

### Типичные lifetimes
| Тип | Lifetime |
|-----|---------|
| Command Handler | `Scoped` (живёт в рамках одной команды) |
| Stateless executor / coordinator | `Singleton` |
| Short-lived service | `Transient` |

> ⚠️ `ExportCoordinator` — `Transient` (а не Singleton), т.к. содержит per-command состояние (словарь процессоров).

---

## CommandContext

Снимок состояния Revit на момент вызова команды. Передаётся диспетчером в `handler.Execute`:

| Свойство | Тип | Описание |
|---------|-----|---------|
| `Document` | `Document` | Активный документ Revit |
| `UiDocument` | `UIDocument` | UI-обёртка документа |
| `ActiveView` | `View` | Текущий активный вид |
| `Selection` | `Selection` | Текущее выделение |

> Не используйте статический `Context.UiApplication` из Nice3point.Revit.Toolkit — используйте `CommandContext`. Детали реализации — [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md).

---

## Логирование

- `ILogger<T>` через constructor injection
- Директория: `~/Documents/RevitBIMFusion/`
- Каждый модуль (`ExportModule`, `WorkerBridge`) — отдельный файл `{Module}.log`
- Хост, CommonUtils, RevitUtils — в общий `RevitBIMFusion.log`
- Serilog: Debug sink + File sink, ежедневная ротация
- Структурированное: `_logger.LogInformation("Processing {Count} items", count)`

---

## Модули

Полный индекс с описанием каждого файла — в [`Modules.md`](Modules.md). Ниже — **концептуальная разбивка по архитектурным категориям**.

### Modules (feature)

#### ExportModule
Экспорт документов в PDF (через виртуальный принтер), DWG, NWC. **3 отдельные кнопки на риббоне** (PDF/DWG/NWC).

```
PrinterPdfCommand (все версии Revit)  │  DwgCommand  │  NwcCommand
  └─ PrinterPdfHandler              │  └─ DwgHandler  │  └─ NwcHandler
       └─ ExportSingleHandler (базовый класс — проверка документа, вызов координатора)
            └─ ExportCoordinator [DI: IEnumerable<IExportProcessor>]
                 ├─ PrinterPdfProcessor  (IExportProcessor) — виртуальный принтер + iTextSharp
                 │    ├─ PrintManager          (печать через System.Drawing.Printing)
                 │    ├─ PdfMerger             (склейка + закладки через iTextSharp)
                 │    └─ PrinterPdfConfig      (singleton defaults в DI)
                 ├─ DwgExportProcessor
                 └─ NwcExportProcessor
```

> **Важно:** старый `PdfExportProcessor` (internal Revit API через `PDFExportOptions`, `doc.Export`) **полностью удалён**. Заменён на `PrinterPdfProcessor` — печать каждого листа во временный PDF через виртуальный принтер, склейка через iTextSharp. PDF доступен на всех версиях Revit, включая 2019.

Добавить новый формат = реализовать `IExportProcessor`, хендлер, dispatched command и кнопку.
Все процессоры и координатор резолвятся через DI — без ручного `new`.

### Bridges (adapter)

#### WorkerBridge
Принимает задачи через JSON-контракт (TaskFile / ResultFile).  
Полная спецификация: [BimPluginContract.md](BimPluginContract.md)

```
WorkerCommand
  └─ WorkerCommandHandler (ICommandHandler)
       ├─ TaskFileParser          (читает task.json из CLI-аргументов или OpenFileDialog)
       ├─ IBimTaskExecutor        (DI: BimTaskExecutor в хосте → ExportCoordinator)
       └─ ResultFileWriter        (атомарная запись result.json)
```

`BimTaskExecutor` живёт в `RevitBIMFusion/Infrastructure/Worker/` и делегирует в `ExportCoordinator` из `ExportModule`. Исполнитель выбирается в `ServiceCollectionBuilder` по `RevitBIMFusion/appsettings.json`: `WorkerBridge.ExecutorType = "Production"` регистрирует `BimTaskExecutor`, `"Mock"` регистрирует `MockBimTaskExecutor`.

> **Это не feature module**, хотя и зарегистрирован через `WorkerBridgeModule.RegisterServices(...)` и имеет кнопку на риббоне. Это **bridge** — адаптер к внешней системе. Когда появится второй bridge (REST API, MS Teams) — выделить в `Bridges/WorkerBridge/` отдельной подпапкой.

---

## Добавить новый модуль

1. Создать C# проект `YourModule`
2. Добавить `YourModule.cs` с методом `static RegisterServices(IServiceCollection)`
3. Добавить `<ProjectReference>` в `RevitBIMFusion.csproj`
4. Вызвать `YourModule.RegisterServices(services)` в `ServiceCollectionBuilder.Build()`
5. Создать диспетчер в `RevitBIMFusion/Commands/Dispatched/`
6. Добавить кнопку в `RibbonPanelBuilder`

> Список существующих dispatched commands, ribbon-кнопок и availability controllers — [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).
