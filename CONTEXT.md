# CONTEXT.md — Domain vocabulary

Термины швов. Алгоритмы — [`Docs/`](Docs).

## Auto-dimension

| Term | Meaning |
|---|---|
| **Perimeter** | Наружная оболочка: flood → грань → offset. [`AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md) |
| **Room boundary** / `RoomBoundaryPipeline` | IFC finish → вес → offset → жадная склейка → победитель → Id. `Build(view, hosts, stop) → DimLine[]` |
| **`DimLine`** | Общая линия плана (`DimensionModels`): комнаты — ось/сегменты, периметр — `Geometry` |
| **`DimLineScore`** | Сумма десяти коэффициентов 0…1 (вес, зазор до грани стены, площадь — средняя по помещениям линии, центр — средний коэффициент, плотность граней (0 или 1), длина, близость пары, помещения пары, параллельная стена между линиями пары, нормали сдвига пары). Жадная склейка не берёт пару ниже `MergeMinScore` (4,5), иначе берёт соседа с большей суммой; отказ в логе `score <счёт><порог> w g a c d l p r b s`. Выбор победителя сравнивает линии: \|разность\| < 0,05 — ничья, обе остаются, в логе `tie`. [`AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#счёт-dimlinescore) |
| **`DimensionLineIds`** | Bound ∪ стыки Г ∪ Outline |
| **Placement** / `DimensionPlacement` | Порядок (плотность references) + TryCreateDimension; snapshot/solve/Apply — сессия |
| **`ExistingLinearDimensionPolicy`** | locked / Grid>прочих оставить |
| **Text layout** | Snapshot → greedy → Apply. [`AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md) |
| **CollectReferences** / **TryCreateDimension** | [`AutoDimension.md` → создание размера](Docs/AutoDimension.md#создание-размера-planlinedimensioner) |

Не швы (не возвращать): `DimensionClassSpans`, `TextLayoutEngine` / `LayoutShortGroups`, `LabelGroupSolver` / `LabelLayoutGroups`, `DimensionCreator`.

## Foundation

- **Plan XYZ** — координаты на Cut Plane (`LevelHelper.GetCutPlaneElevation`); направления XY (`Z = 0`).
- **Adapter** — тонкая Revit-обёртка над чистой логикой. Один адаптер = гипотетический шов, два = реальный.
- **Frozen zone** — [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md).
