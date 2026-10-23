# Архитектура решения

Host `RevitBIMFusion` + модули `DrawingExportModule`, `WorkerBridge`, `AutoDimensionModule`, `ElementInfoModule` + infra `CommonUtils`, `GeometryUtils`, `RevitUtils`. `Installer/` не в `.sln` — MSI собирает `Release.Rxx` хоста.

Карта проектов: [`AGENTS.md → Projects`](../AGENTS.md#projects).

## Composition Root

`AppServices.Initialize()` — явная регистрация, без DI-контейнера. Handler — на каждый вызов; координаторы и процессоры переиспользуются. Команды в `ResolveHelper.BeginAssemblyResolveScope` (Revit 2023+).

```
Application.OnStartup()
  ├── AssemblyResolver.Install()
  ├── AbortOnIncompleteDeploy()
  ├── AppServices.Initialize()
  ├── RibbonPanelBuilder.Create()
  └── REVITBIMFUSION_TASK_FILE? → ExternalEvent
```

## Паттерн команд

```csharp
public sealed class ExportPdfCommand : RevitApplicationCommand<ExportPdfHandler>;
```

Обработчик — `IApplicationCommandHandler.Execute(ExternalCommandData, out string message)`. `async/await` в командах Revit API нет.

## Модули

- **`DrawingExportModule`** — PDF/DWG/NWC/IFC/DATA. Алгоритм: [`Export.md`](Export.md).
- **`WorkerBridge`** — TaskFile/ResultFile. Контракт: [`BimPluginContract.md`](BimPluginContract.md).
- **`AutoDimensionModule`** — лента AUTODIM (**Run**, **Settings**) и окно настроек алгоритма. Средняя глубина до осей/граней стен и запас текста используют общий `MeanDepthProfile.MeasureMeanDepth`; адаптеры только готовят геометрию и единицы. Алгоритм: [`AutoDimension.md`](AutoDimension.md).
- **`ElementInfoModule`** — кнопка **INFO**: категория, тип, Id и основные параметры выбранных элементов в буфер; у линий — стиль и длина. Окно показывает число элементов и категории. Формат: [`ElementInfo.md`](ElementInfo.md).

## Добавление нового модуля

1. Проект библиотеки + ссылка в `RevitBIMFusion.csproj`.
2. Сервисы и обработчик в `AppServices.Initialize()` / `ResolveHandlerType`.
3. Интерактив — кнопка в `RibbonPanelBuilder`. Headless — `IWorkerCommand` в `AppServices` (`WorkerCommandHandler` не править).

Релиз: [`CONTRIBUTING.md`](../CONTRIBUTING.md#release-versioning--process). MSI: [`Installer/AGENTS.md`](../Installer/AGENTS.md).
