# RevitBIMFusion (хост) — AI Agent Guide

Точка входа add-in, DI-сборка, лента Revit, диспетчеры команд.

## Структура

```
RevitBIMFusion/
├── Application.cs                              # ExternalApplication: старт DI + ribbon
├── Commands/
│   ├── Dispatched/                             # RevitCommand<THandler> обёртки
│   │   ├── PrinterPdfCommand.cs      # PDF (через виртуальный принтер, все версии Revit)
│   │   ├── DwgCommand.cs             # DWG
│   │   ├── NwcCommand.cs             # NWC
│   │   └── WorkerCommand.cs          # Worker Bridge
│   └── General/
│       └── StartupCommand.cs
└── Infrastructure/
    ├── Hosting/
    │   └── ServiceCollectionBuilder.cs         # Сборка IServiceProvider, регистрация модулей
    ├── Ui/
    │   └── RibbonPanelBuilder.cs               # Создание панелей и кнопок ленты
    ├── Availability/                            # 1 контроллер доступности
    │   └── ViewAvailability.cs
    ├── Worker/
    │   ├── BimTaskExecutor.cs                  # Production-исполнитель IBimTaskExecutor
    │   └── MockBimTaskExecutor.cs              # Mock-исполнитель для отладки WorkerBridge
    └── DependencyInjection/
        ├── Infrastructure.cs             # Зарезервировано для cross-module registrations
        ├── LoggingExtensions.cs                # Serilog: файл + Debug sink
        └── ServiceCollectionExtensions.cs      # Зарезервировано для будущих extension-точек
```

## Поток запуска

```
Revit загружает AddIn
  └─ Application.OnStartup(UIControlledApplication)
       ├─ ServiceCollectionBuilder.Build()
       │    ├─ Infrastructure.RegisterServices()   # Serilog, базовые сервисы
       │    ├─ ExportModuleModule.RegisterServices()
       │    ├─ WorkerBridgeModule.RegisterServices()
       │    ├─ appsettings.json → WorkerBridge.ExecutorType
       │    ├─ IBimTaskExecutor = BimTaskExecutor | MockBimTaskExecutor
       │    └─ ServiceProviderHost.Services = provider
       └─ RibbonPanelBuilder.Create(uiApp)
            ├─ panel.AddPushButton<DwgCommand>(...)
            ├─ panel.AddPushButton<NwcCommand>(...)
            ├─ panel.AddPushButton<PrinterPdfCommand>(...)
            └─ panel.AddPushButton<WorkerCommand>(...)
```

## Добавить новый модуль

1. Добавить `ProjectReference` на новый модуль в `RevitBIMFusion.csproj`
2. Вызвать `YourModule.RegisterServices(services)` в `ServiceCollectionBuilder.Build()`
3. Создать `YourDispatchedCommand : RevitCommand<YourHandler>` в `Commands/Dispatched/`
4. Добавить кнопку в `RibbonPanelBuilder.Create()`

## WorkerBridge executor config

`RevitBIMFusion/appsettings.json`:

```json
{
  "WorkerBridge": {
    "ExecutorType": "Production"
  }
}
```

| Значение | Исполнитель | Назначение |
|----------|-------------|------------|
| `Production` | `BimTaskExecutor` | Реальный экспорт через `ExportCoordinator` |
| `Mock` | `MockBimTaskExecutor` | Отладка WorkerBridge без реального экспорта |

## Контроллеры доступности

Каждый контроллер реализует `IExternalCommandAvailability.IsCommandAvailable()`:

| Контроллер | Условие | Используется |
|-----------|---------|-------------|
| `ViewAvailability` | Активный графический вид | PDF, DWG, NWC кнопки |

Все три кнопки экспорта используют один контроллер — экспорт доступен, пока открыт любой графический вид.

## Алгоритм

Описание потока команд и архитектуры — в [`Docs/Architecture.md`](../Docs/Architecture.md).
