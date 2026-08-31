# CONTEXT.md — Domain vocabulary

Shared language for architecture reviews and seam naming in RevitBIMFusion.
Terms below are the concepts worth treating as first-class module boundaries.
Full algorithms live in [`Docs/`](Docs) — here only the term, one-line meaning, and canonical doc.

## Auto-dimension pipeline (hottest subsystem)

| Term | Meaning | Canonical doc |
|------|---------|---------------|
| **Perimeter** | Flood-fill наружного контура → offset-контур → offset-стороны с `DimensionElementIds`. | [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md) |
| **PerimeterPipeline** (seam) | `Build(view, collected, hosts) → ContourLine[]` — Finder + Contour + Offset внутри; `floodGrid` не наружу. | `AutoDimensionModule/Services/PerimeterPipeline.cs` |
| **Room boundary** | Per-room IFC finish-контур → вес → локальный merge → offset → общий merge → hole-пары/дубли → размерные Id. | [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md) |
| **RoomBoundaryPipeline** (seam) | `Build(view, hosts, log) → RoomLine[]` с Ids (02→07). RB TX снаружи. Внутренний seam `Refine` — offset→extend→merge→hole→cull без Ids; targets собирает Build. | `AutoDimensionModule/Services/RoomBoundaryPipeline.cs` |
| **RoomLine** | Каноническая линия комнаты для Refine/размеров: axis span, weight, `RoomRef` (id/area/uniqueId); Revit `Room` — только в Collector при сборке сегментов; `Line` на сегменте пока остаётся. | `AutoDimensionModule/Models/DimensionModels.cs` |
| **DimensionLineIds** (seam) | Один контракт Id размерной линии: Bound ∪ along / end-joins ∪ outline; outline — port (prod `PlanHostSnapshot`, tes `DimensionIdSearchHost`). | `AutoDimensionModule/Services/DimensionLineIds.cs` |
| **Dimension placement** | Упорядоченная постановка цепочек на плане: периметр → горизонтальные комнаты → вертикальные (внутри группы — больше уникальных BoundElementId на длину первыми); включает TryCreate и Text layout. Existing dimension disposition, seed Session и debug — снаружи. | [`Docs/AutoDimension.md`](Docs/AutoDimension.md) |
| **DimensionPlacement** | Module Dimension placement. Внешний вход — `Place` (void): порядок + TryCreate + Text layout. TX, Cleaner, Session seed, debug — у координатора. | `AutoDimensionModule/Services/DimensionPlacement.cs` |
| **DimensionPlacer** | Внутренний seam порядка внутри Dimension placement: `Plan` tes-linked, снаружи не торчит. | `AutoDimensionModule/Services/DimensionPlacer.cs` |
| **Existing dimension disposition** | Правила Ignore/Keep/CollectOutlines/Delete для линейных на виде: извлечение Facts (в т.ч. API-ловушка `IsLocked` у цепочек) + Decide в одном модуле; Cleaner — только Delete. | `ExistingLinearDimensionPolicy` (+ `.Revit`) / Cleaner |
| **Text layout** | Раскладка подписей: движок `Exact` (стадийный точный); эталон `000`, seed коллизий — locked `TextPosition`. Session — единственный Revit adapter. | [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md) |
| **Создание размера (TryCreate)** | Общий контракт периметра и помещений: вынос концов, отбор граней, Outline-полоса Id. | [`Docs/AutoDimension.md` → «Создание размера»](Docs/AutoDimension.md) |

_Avoid (removed / not a seam):_ `DimensionClassSpans` — FIT/SHORT живут в ExactEngine; `DimensionCreator` — pass-through Place, глубина в TryCreate и Text layout Session.

## Foundation

| Term | Meaning |
|------|---------|
| **Topology point** | Pure 2D point in `GeometryUtils`; AutoDimension plan geometry uses native `XYZ` (`ToPlanar` / `ToTopologyPoint` at the GeometryUtils boundary). |
| **Adapter** | Thin Revit-coupled wrapper over pure logic (e.g. `PlanLineDimensioner`, `TopologyXyz`). The real decision lives behind it. |
| **Frozen zone** | `RevitUtils`: полностью неиспользуемые классы не удалять; в используемых классах мёртвые методы и дубликаты можно. — [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) |

## Design vocabulary (from /codebase-design)

module · interface · depth · seam · adapter · leverage · locality.
Rule of thumb used: **one adapter = hypothetical seam, two = real seam.**

## Architecture decisions

- [`docs/adr/0001-keep-face-pick-overhang-split.md`](docs/adr/0001-keep-face-pick-overhang-split.md) — FacePick/Overhang не складывать в Dimensioner.
