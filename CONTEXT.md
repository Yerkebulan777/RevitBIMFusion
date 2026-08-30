# CONTEXT.md — Domain vocabulary

Shared language for architecture reviews and seam naming in RevitBIMFusion.
Terms below are the concepts worth treating as first-class module boundaries.
Full algorithms live in [`Docs/`](Docs) — here only the term, one-line meaning, and canonical doc.

## Auto-dimension pipeline (hottest subsystem)

| Term | Meaning | Canonical doc |
|------|---------|---------------|
| **Perimeter** | Flood-fill наружного контура → offset-контур → offset-стороны с `DimensionElementIds`. | [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md) |
| **Room boundary** | Per-room IFC finish-контур → вес → локальный merge → offset → общий merge → hole-пары/дубли → размерные Id. | [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md) |
| **RoomBoundaryPipeline** (seam) | `Build(view, hosts, log) → RoomLine[]` с Ids (02→07). RB TX снаружи. Внутренний seam `Refine` — offset→extend→merge→hole→cull без Ids; targets собирает Build. | `AutoDimensionModule/Services/RoomBoundaryPipeline.cs` |
| **Dimension placement** | Порядок цепочек: периметр → горизонтальные комнаты → вертикальные, внутри группы больше уникальных BoundElementId на длину линии первыми. | [`Docs/AutoDimension.md`](Docs/AutoDimension.md) |
| **DimensionPlacer** (seam) | Чистый (Revit-free) планировщик порядка — `Plan(perimeter, rooms)`. `Plan` — тестовая поверхность. | `AutoDimensionModule/Services/DimensionPlacer.cs` |
| **DimensionCreator** (adapter) | `Place(line, ids, type, context)` = `PlanLineDimensioner.TryCreate` + раскладка текста; Revit-байндинг за адаптером. | `AutoDimensionModule/Services/DimensionCreator.cs` |
| **Text layout** | Раскладка подписей: движок `Exact` (стадийный точный); эталон `000`, seed коллизий — locked `TextPosition`. | [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md) |
| **Создание размера (TryCreate)** | Общий контракт периметра и помещений: вынос концов, отбор граней, Outline-полоса Id. | [`Docs/AutoDimension.md` → «Создание размера»](Docs/AutoDimension.md) |

## Foundation

| Term | Meaning |
|------|---------|
| **Topology point** | Pure 2D point used by `GeometryUtils`; `TopologyXyz` — единственный адаптер `XYZ` ↔ `TopologyPoint`. |
| **Adapter** | Thin Revit-coupled wrapper over pure logic (e.g. `PlanLineDimensioner`, `TopologyXyz`). The real decision lives behind it. |
| **Frozen zone** | `RevitUtils`: полностью неиспользуемые классы не удалять; в используемых классах мёртвые методы и дубликаты можно. — [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) |

## Design vocabulary (from /codebase-design)

module · interface · depth · seam · adapter · leverage · locality.
Rule of thumb used: **one adapter = hypothetical seam, two = real seam.**
