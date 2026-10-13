# CONTEXT.md — Domain vocabulary

Термины швов. Алгоритмы — [`Docs/`](Docs).

## Auto-dimension

| Term | Meaning |
|---|---|
| **Perimeter** | Наружная оболочка: flood → грань → offset. [`AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md) |
| **Room boundary** / `RoomBoundaryPipeline` | IFC finish → вес → offset → жадная склейка → победитель → Id. `Build(view, hosts, stop) → DimLine[]` |
| **`DimLine`** | Общая линия плана (`DimensionModels`): комнаты — ось/сегменты, периметр — `Geometry` |
| **`DimLineScore`** | Счёт одной линии: сумма восьми коэффициентов 0…1 (вес, зазор до грани стены, площадь — средняя по помещениям линии, центр — средний коэффициент, плотность граней (0 или 1), свои стены, длина — длиннее лучше, коллизии — стены и колонны, которые режет линия: меньше лучше). Пишется в `DimLine.Score`. Проход пар в помещении и выбор победителя сравнивают линии: \|разность\| < 0,05 — ничья, обе остаются, в логе `tie`. [`AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#счёт-dimlinescore) |
| **`DimPairScore`** | Счёт пары на этапе 09: семь коэффициентов 0…1 (близость осей, помещения, стена между, нормали, совпадение веса, ряды текста, запас до стены). Счёт склейки = счёт новой линии + счёт пары; выбирает соседа при равном охвате. Коллинеарные пары используют половину общего допуска и проходят без `MergeMinScore`; остальные — полный допуск и счёт ≥ 5. Общая комната или обе линии без комнат дают +500 мм до поправок на нормали и метод. [Правила](Docs/AutoDimension-Rooms.md#09-комбинированная-склейка) |
| **Замер линии** / `DimLineContext` | Факты линии для этапа в одном порядке: снятие параллельных стен → вес → зазоры → свои стены → `DimLineScore`. Один на прогон: вид, references, оси стен (дотягивание, свои), стены зазора, свои стены, номера новых линий (`TraceIds` — не замер, нужен склейкам). Линия на выходе конвейера измерена; до 07 счёта может не быть |
| **Параметры вида на прогон** / `PlanViewRun` | Секущая, типы размеров H/V и минимальная длина кривой документа. Одни на прогон: линия `DimLine` → `Line` и тип размера. Та же секущая у геометрии хостов — `PlanHostSnapshot.CutElevation`. Пороги (`DimensionThresholds`) сюда не входят |
| **`TraceId`** / `TraceIds` | Номер линии прогона по порядку создания: периметр → помещения от больших к малым → склейки. Меньший — раньше создана, разрешает ничьи на 07 и при выборе соседа на 09. Склейка помнит родителей |
| **`DimensionLineIds`** | Bound ∪ стыки Г ∪ Outline |
| **Placement** / `DimensionPlacement` | Порядок (плотность references) + TryCreateDimension; snapshot/solve/Apply — сессия |
| **`ExistingLinearDimensionPolicy`** | locked / Grid>прочих оставить |
| **Text layout** | Snapshot → greedy → Apply. [`AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md) |
| **CollectReferences** / **TryCreateDimension** | [`AutoDimension.md` → создание размера](Docs/AutoDimension.md#создание-размера-planlinedimensioner) |

Не швы (не возвращать): `DimensionClassSpans`, `TextLayoutEngine` / `LayoutShortGroups`, `LabelGroupSolver` / `LabelLayoutGroups`, `DimensionCreator`, таблица допуска пары по этапам (правила 06/07/09/11 разные; сводка — [`AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#условия-пары-и-куда-встаёт-ось), общие куски — методы `MergeFrame`), объект «стены плана» с методами (запросы `PlanWallAxes` — чистые функции по 1–3 вызывающих; какие стены — `DimLineContext`), запуск этапов через таблицу (у этапов помещения и плана разные входы; описания — `DimensionSettingsCatalog.Stages`, запуск — два `switch`).

## Foundation

- **Plan XYZ** — координаты на Cut Plane (`LevelHelper.GetCutPlaneElevation`); направления XY (`Z = 0`).
- **Adapter** — тонкая Revit-обёртка над чистой логикой. Один адаптер = гипотетический шов, два = реальный.
- **Frozen zone** — [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md).
