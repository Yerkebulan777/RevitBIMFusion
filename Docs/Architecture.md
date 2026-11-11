# Архитектура решения

Host `RevitBIMFusion` + модули `DrawingExportModule`, `WorkerBridge`, `AutoDimensionModule`, `ElementInfoModule` + infra `CommonUtils`, `GeometryUtils`, `RevitUtils`. `Installer/` не в `.sln` — MSI собирает `Release.Rxx` хоста.

Карта проектов: [`AGENTS.md → Projects`](../AGENTS.md#projects).

Инфраструктура CommonUtils: директории создаются через `Directory.CreateDirectory`. Метаданные этапов AutoDIM — `DimensionSettingsCatalog.GetStage(step)`, настройки PDF24 — `Pdf24VirtualPrinter`.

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
- **`WorkerBridge`** — TaskFile/ResultFile. AUTODIM зарегистрирован в хосте через `AutoDimensionWorkerCommand`: лента и batch используют общий координатор; batch откатывает каждый вид без сохранения RVT. Протокол и запуск — [WorkerBridge AUTODIM](BimPluginContract.md#autodim), [run-autodim](../.agents/skills/run-autodim/SKILL.md).
- **`AutoDimensionModule`** — лента AUTODIM (**Run**, **Settings**, **Copy to Floors**). Средняя глубина по пробам для сдвига, Proportion и текста использует общий `MeanDepthProfile.MeasureMeanDepth`; адаптеры только готовят геометрию, предел глубины, шаг и единицы. При сдвиге препятствия включают стены, сохранённые размеры вида и другие новые размерные линии; глубина кандидата измеряется заново в направлении его сдвига. Алгоритм: [`AutoDimension.md`](AutoDimension.md).
- **`ElementInfoModule`** — кнопка **PARAMS**: категория, тип, Id и основные параметры выбранных элементов в буфер; у линий — стиль и длина. Окно показывает число элементов и категории. Формат: [`ElementInfo.md`](ElementInfo.md).

## Управление связями Worker

`RevitUtils.Helpers.LinkRules.SelectKeepers` выполняет последовательную дедупликацию имён; keeper меняется только после успешного синхронного callback удаления. `ApplyLinkRule` применяет STR/ELE-правила и формирует пользовательский результат: Unloaded и намеренная фильтрация STR не создают warning, Invalid сохраняет прежние сообщения. Оба входа проверяются без Revit в `LinkRulesTests`. `LinkHelper` владеет ленивым чтением API, `CheckLinks`, фактическим Delete и журналом; общий вход вызывается только экспортным Worker после audit/detach, без сохранения RVT.

## Внутренние модули AutoDIM

- `DimensionCopyTextLayout` готовит раскладку источника и план переноса на копию через два общих входа без живой сессии Revit: пространственный порядок сегментов, середины интервалов, нормализация смещений, штатное положение текста и перенос выноски. Читатели текста и целевых Origin вызываются после проверки состава сегментов. `DimensionCopySourceReader` читает свойства, `DimensionCopyText` записывает текст до выноски и сохраняет прежние пропуски и диагностику. Сценарии от источника до плана копии проверяются в `DimensionCopyTextLayoutTests`.
- `DimensionCopyGeometry.InspectCreatedChain` принимает решение по снимкам линии и witness: XY, хосты, координаты и фактические сегменты, включая допустимый обратный порядок. Статус возвращается отдельно от текста отказа. `DimensionCopyCreator` читает Revit и управляет транзакцией; переданный читатель значений вызывается только после проверки геометрии. Тесты проходят через тот же вход без Revit.
- `DimensionCopyDuplicateDetector.FindDuplicate` выбирает существующий размер по снимкам без Revit: provenance, подпись, та же линия, соседство и приоритет статусов; возвращает статус и Id. `DimensionCopyPreflight` читает снимки и пишет журнал. Проверки выбора проходят через тот же вход в `AutoDimensionModule.Tests`.
- `LabelLayoutReuse.TryReuseForecast` объединяет проверку входов раскладки и фактически принятых цепочек: число, уникальность и порядок `TraceId`, точное совпадение witness после сортировки и соответствие каждой подписи её цепочке. Прогноз хранится одним снимком вместе с цепочками. `DimensionTextLayoutSession` только читает Revit; чтение измерений и связей подписей вызывается после соответствующих проверок, со штатной остановкой на первом несовпадении. Полное решение проверяется в `LabelLayoutForecastReuseTests` без Revit.
- `LabelApply.MeasureAppliedLayout` подтверждает результат записи по ключам снимков и фактическим позициям, затем считает U/C/Unread. `DimensionTextLayoutSession` читает позиции и препятствия Revit; координатор вызывает подтверждение после транзакции Apply. Тот же вход проверяется без Revit в `LabelApplyTests`.
- `TextLayoutPreparation` готовит подписи и комнатный контекст одинаково для прочитанных сегментов и прогноза. Индекс помещений, пробы, кеш и статистика живут на один прогон; чтение геометрии, типов размеров и проверка через Revit остаются в `DimensionTextLayoutSession`.
- `ReferenceLedger.BuildSegments` оценивает весь упорядоченный снимок частей одним вызовом и возвращает каждую `LedgerPiece` вместе с её пересчитанной `DimLine` (`Source`). Отклонённые пробы не подменяют данные сохранённого снимка; повторный вызов оценки для сборки результата не нужен. `DimensionPlacement` готовит и измеряет части через Revit и существующий кеш замеров, пересчитывает соседские коэффициенты, затем создаёт цепочки из возвращённых данных. Сервисы декомпозированы на компактные методы (<80 строк) с первичными конструкторами, горячие циклы используют однопроходные алгоритмы с предвыделенной ёмкостью списков, а контекст размещения инкапсулирован в структуры (`BatchArrangementContext`, `DimensionPlacementGridStats`).
- `PlanEvaluation` оценивает подготовленный план целиком: порядок ledger, сохранённые опоры, `R0`, подписи, пересечения, раскладка и конфликты. `DimensionPlan` собирает данные Revit, строит кандидаты осей, запускает поиск и применяет выбранные сдвиги. Оценка не требует живой Revit-сессии.
- `PlanVerification` собирает сравнения прогноза с фактом. `CompleteRun` объединяет проверки Creation/Apply, дубли сегментов, пересечения, полноту создания и чтения текста, учёт сохранённых размеров; возвращает признак качества для журнала и готовый `DimensionResult` с прежним приоритетом сообщений. Сверка после `NewDimension` и подтверждение после Apply остаются разными фазами; координатор читает снимки, пишет журнал и возвращает результат только после успешного восстановления видимости и завершения группы транзакций. Потерянные или непрочитанные измерения по-прежнему вызывают откат до `CompleteRun`. Геометрические предикаты остаются в `LabelGeometry`.

Эти модули проверяются через `AutoDimensionModule.Tests` без Revit. Владение транзакциями, алгоритм поиска и статические пороги ([ADR 0001](adr/0001-dimension-thresholds-stay-static.md)) сохраняются.

## Добавление нового модуля

1. Проект библиотеки + ссылка в `RevitBIMFusion.csproj`.
2. Сервисы и обработчик в `AppServices.Initialize()` / `ResolveHandlerType`.
3. Интерактив — кнопка в `RibbonPanelBuilder`. Headless — `IWorkerCommand` в `AppServices` (`WorkerCommandHandler` не править).

Релиз: [`CONTRIBUTING.md`](../CONTRIBUTING.md#release-versioning--process). MSI: [`Installer/AGENTS.md`](../Installer/AGENTS.md).
