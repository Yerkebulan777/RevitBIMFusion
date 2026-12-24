# Архитектура решения

Хост `RevitBIMFusion` подключает функциональные модули, модули используют общие библиотеки. Список проектов и ролей — [AGENTS](../AGENTS.md#projects).

```
RevitBIMFusion (лента, AppServices)
 ├── DrawingExportModule · WorkerBridge · AutoDimensionModule · ClashWorksModule · FamilyAutoValidator
 └── общие: RevitUtils → GeometryUtils, CommonUtils
```

## Композиция

Контейнера DI нет: `AppServices.Initialize()` создаёт общие координаторы и процессоры, команда ленты получает типизированную фабрику обработчика.

```
Application.OnStartup()
 ├── AssemblyResolver.Install()
 ├── AbortOnIncompleteDeploy()
 ├── AppServices.Initialize()
 ├── RibbonPanelBuilder.Create()
 └── REVITBIMFUSION_TASK_FILE? → ExternalEvent
```

```csharp
public sealed class ExportPdfCommand() : RevitApplicationCommand<ExportPdfHandler>(
    static () => new ExportPdfHandler(AppServices.Exports, LoggerFactory.CreateLogger<ExportPdfHandler>()));
```

Обработчик реализует `IApplicationCommandHandler.Execute` и работает в потоке Revit без `async/await`.

## Модули

- **Экспорт** — один `ExportCoordinator` для ленты и Worker. [Export](Export.md)
- **WorkerBridge** — задания без интерфейса; команда — `IWorkerCommand`. [Контракт](BimPluginContract.md)
- **AutoDIM** — лента и пакетный прогон используют общий `PlanDimensionCoordinator`. [AutoDimension](AutoDimension.md)
- **ClashWorks** — немодальное окно, изменения модели через `ExternalEvent`. [ClashWorks](ClashWorks.md)
- **FamilyAutoValidator** — проверка семейств через Family Manager. [FAMVAL](BimPluginContract.md#famval)
- **ElementInfo** — кнопка **Копировать ID**. [ElementInfo](ElementInfo.md)

## Общие принципы

- **Решение отдельно от Revit.** Чтение и запись API остаются в координаторах и обработчиках, правила — в чистых классах, которые тестируются без Revit.
- **Общие операции Revit API** — в `RevitUtils.Helpers`; ищите готовый метод там, прежде чем писать новый.
- **Окна** используют общий словарь `Ui/PluginStyles.xaml`.

## Добавление нового модуля

1. Проект библиотеки, ссылка в `RevitBIMFusion.csproj` и свой `AGENTS.md`.
2. Общие сервисы — в `AppServices.Initialize()`, фабрика обработчика — в `RevitApplicationCommand`.
3. Кнопка — в `RibbonPanelBuilder`, задание без интерфейса — `IWorkerCommand` в `AppServices`.
