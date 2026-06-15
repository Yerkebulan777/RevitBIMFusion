# RevitBIMFusion (хост) — AI Agent Guide

Точка входа add-in, DI-сборка, лента Revit, диспетчеры команд.

## Структура

```
RevitBIMFusion/
├── Application.cs                              # ExternalApplication: старт DI + ribbon
├── Commands/
│   ├── Dispatched/                             # DispatchedRevitCommand<THandler> обёртки
│   │   ├── PdfDispatchedCommand.cs             # PDF (#if !REVIT2019)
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
    ├── Availability/                            # 10 контроллеров доступности
    │   ├── DocumentAvailabilityController.cs
    │   ├── GraphicalViewAvailabilityController.cs
    │   ├── ProjectAvailabilityController.cs
    │   ├── SelectionAvailabilityController.cs
    │   ├── View3DAvailabilityController.cs
    │   ├── ViewPlanAvailabilityController.cs
    │   ├── ViewScheduleAvailabilityController.cs
    │   ├── ViewSectionAvailabilityController.cs
    │   ├── ViewSheetAvailabilityController.cs
    │   └── FamilyAvailabilityController.cs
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
            ├─ (#if !REVIT2019) panel.AddPushButton<PdfDispatchedCommand>(...)
            └─ panel.AddPushButton<WorkerDispatchedCommand>(...)
```

## Добавить новый модуль

1. Добавить `ProjectReference` на новый модуль в `RevitBIMFusion.csproj`
2. Вызвать `YourModule.RegisterServices(services)` в `ServiceCollectionBuilder.Build()`
3. Создать `YourDispatchedCommand : DispatchedRevitCommand<YourHandler>` в `Commands/Dispatched/`
4. Добавить кнопку в `RibbonPanelBuilder.Create()`

## Контроллеры доступности

Каждый контроллер реализует `IExternalCommandAvailability.IsCommandAvailable()`:

| Контроллер | Условие |
|-----------|---------|
| `DocumentAvailabilityController` | Открытый документ |
| `GraphicalViewAvailabilityController` | Активный графический вид |
| `ProjectAvailabilityController` | Документ — проект (не семейство) |
| `View3DAvailabilityController` | Активный 3D-вид |
| `ViewSheetAvailabilityController` | Активный лист |
| `ViewPlanAvailabilityController` | Активный вид плана |
| `ViewSectionAvailabilityController` | Активный разрез |
| `ViewScheduleAvailabilityController` | Активная таблица |
| `SelectionAvailabilityController` | Есть выделение |
| `FamilyAvailabilityController` | Документ — семейство |

## Алгоритм

Описание потока команд и архитектуры — в [`Docs/Architecture.md`](../Docs/Architecture.md).
