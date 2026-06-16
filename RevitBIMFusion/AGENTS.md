# RevitBIMFusion (хост) — AI Agent Guide

Точка входа add-in, DI-сборка, лента Revit, диспетчеры команд.

## Структура

```
RevitBIMFusion/
├── Application.cs                              # ExternalApplication: старт DI + ribbon
├── Commands/
│   ├── Dispatched/                             # DispatchedRevitCommand<THandler> обёртки
│   │   ├── PrinterPdfDispatchedCommand.cs      # PDF (через виртуальный принтер, все версии Revit)
│   │   ├── DwgDispatchedCommand.cs             # DWG
│   │   ├── NwcDispatchedCommand.cs             # NWC
│   │   └── WorkerDispatchedCommand.cs          # Worker Bridge
│   └── General/
│       └── StartupCommand.cs
└── Infrastructure/
    ├── Hosting/
    │   └── ServiceCollectionBuilder.cs         # Сборка IServiceProvider, регистрация модулей
    ├── Ui/
    │   └── RibbonPanelBuilder.cs               # Создание панелей и кнопок ленты
    ├── Availability/                            # 1 контроллер доступности
    │   └── GraphicalViewAvailabilityController.cs
    ├── Worker/
    │   └── BimTaskExecutor.cs                  # Production-исполнитель IBimTaskExecutor
    └── DependencyInjection/
        ├── InfrastructureModule.cs             # Зарезервировано для cross-module registrations
        ├── LoggingExtensions.cs                # Serilog: файл + Debug sink
        └── ServiceCollectionExtensions.cs      # Зарезервировано для будущих extension-точек
```

## Поток запуска

```
Revit загружает AddIn
  └─ Application.OnStartup(UIControlledApplication)
       ├─ ServiceCollectionBuilder.Build()
       │    ├─ InfrastructureModule.RegisterServices()   # Serilog, базовые сервисы
       │    ├─ ExportModuleModule.RegisterServices()
       │    ├─ WorkerBridgeModule.RegisterServices()
       │    └─ ServiceProviderHost.Services = provider
       └─ RibbonPanelBuilder.Create(uiApp)
            ├─ panel.AddPushButton<DwgDispatchedCommand>(...)
            ├─ panel.AddPushButton<NwcDispatchedCommand>(...)
            ├─ panel.AddPushButton<PrinterPdfDispatchedCommand>(...)
            └─ panel.AddPushButton<WorkerDispatchedCommand>(...)
```

## Добавить новый модуль

1. Добавить `ProjectReference` на новый модуль в `RevitBIMFusion.csproj`
2. Вызвать `YourModule.RegisterServices(services)` в `ServiceCollectionBuilder.Build()`
3. Создать `YourDispatchedCommand : DispatchedRevitCommand<YourHandler>` в `Commands/Dispatched/`
4. Добавить кнопку в `RibbonPanelBuilder.Create()`

## Контроллеры доступности

Каждый контроллер реализует `IExternalCommandAvailability.IsCommandAvailable()`:

| Контроллер | Условие | Используется |
|-----------|---------|-------------|
| `GraphicalViewAvailabilityController` | Активный графический вид | PDF, DWG, NWC кнопки |

Все три кнопки экспорта используют один контроллер — экспорт доступен, пока открыт любой графический вид.

## Алгоритм

Описание потока команд и архитектуры — в [`Docs/Architecture.md`](../Docs/Architecture.md).
