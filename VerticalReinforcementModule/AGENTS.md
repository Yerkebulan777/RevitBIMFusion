# VerticalReinforcementModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Общий план для реализации армирования стен.txt`](Общий%20план%20для%20реализации%20армирования%20стен.txt).

Пользовательская команда: армирование **одной выбранной несущей стены** на активном виде. Ribbon-кнопка, **не** в Worker. Диалогов нет — все геометрические параметры определяются автоматически.

## Structure

| Path | Role |
|------|------|
| `Core/WallReinforcementCoordinator.cs` | Оркестратор: проверка выбора (ровно одна стена `OST_Walls`, не витраж), pipeline этапов 1→5 в одном `Transaction`, rollback при сбое |
| `Core/WallReinforcementConstants.cs` | Все мм-константы раскладки + `Ft(mm)` через `UnitManager.MmToFoot`; плейсхолдеры `AnchorageLengthMm`/`LapSpliceMm` помечены TODO (СП 63.13330) |
| `Core/WallReinforcementResult.cs` | `Success` / `Cancelled` / `Failure(message)` |
| `Models/WallReinforcementModels.cs` | DTO: `WallGeometryInput`, `VerticalBarPlan`, `HorizontalBarPlan`, `StudPlan`, `WallReinforcementPlan` |
| `Services/WallGeometryService.cs` | Этап 1: ось/длина/высота/толщина/отметки, плита под стеной (AABB), WRN на дугу/отсутствие плиты |
| `Services/RebarHostDataService.cs` | Этап 1.3: защитные слои 25/50/50; `SetCoverWithOffsetRegions` (2023+) / `SetCover` (2019–2022) |
| `Services/RebarBarTypeResolver.cs` | `TryResolve` по имени-марке + диаметру, fallback по `BarDiameter`, кэш на запуск |
| `Services/VerticalBarLayoutService.cs` | Этап 2: ряды ±нормаль, Г-отгон, `floor(Length/Step)+1` cтержней на ряд |
| `Services/HorizontalBarLayoutService.cs` | Этап 3: 6 отметок × 2 слоя, сегментация > 11.7 м с нахлёстом |
| `Services/StudLayoutService.cs` | Этап 4: узлы шахматной сетки 400×400, `(row + col) % 2 == 0` |
| `Services/RebarCreationService.cs` | Этап 5: TODO-заглушки создания `Rebar`; коллизии и параметризация — TODO |

## Entry

- Ribbon `WallReinforcementCommand` (host) → `WallReinforcementHandler` → `WallReinforcementCoordinator.Execute(uidoc)`.
- Требование: ровно одна выбранная несущая стена (категория `OST_Walls`, `WallType.Kind != WallKind.Curtain`); иначе `Failure` с понятным сообщением.
- Лог: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\WALLREINF\{DocumentName} WALLREINF.log`. Этапные INFO-сводки (формат зафиксирован):
  - `wall {id}: {len}x{height} mm, t={width}` — этап 1 (len/height/width в мм)
  - `vert {count} bars x2 rows` — этап 2
  - `hor {count} runs x6 rows x2 layers` — этап 3
  - `studs {count}` — этап 4
  - `created {count} rebars` — этап 5

## Cross-version (обязательные места)

- `RebarHostData.SetCover(ElementId, RebarCoverType, RebarCoverType)` — 2019–2022; `SetCoverWithOffsetRegions(IList<RebarCoverType>, IList<double>, RebarCoverType)` — только 2023+. Гвард `#if REVIT2023 || REVIT2024 || REVIT2025 || REVIT2026`.
- `Rebar.CreateFromCurves` — сигнатура менялась между версиями: в заглушках TODO и комментарий «проверить overload для 2019/2025+».
- `ElementId.IntegerValue` удалён в 2026 → сравнение категории через `== new ElementId(BuiltInCategory.…)`.
- `WallType.Width` — есть во всех целевых версиях (проверить при первом прогоне в Revit).
- `WALL_USER_HEIGHT_PARAM` — одинаковый `BuiltInParameter` во всех версиях.

## Константы-плейсхолдеры

`AnchorageLengthMm` (300) и `LapSpliceMm` (400) — предположительные значения, требуют консультации конструктора (СП 63.13330). TODO-комментарии в `WallReinforcementConstants.cs`; при рефакторинге не терять их.

## Вне области (не реализовывать в каркасе)

Полная реализация создания Rebar, диалог настроек, Worker-интеграция, тесты (net8-линковка чистых файлов — следующий шаг после реализации математики), `Docs/WallReinforcement.md` (создать при реализации, не в каркасе).
## Ponytail-audit / «bloat review» — находки НЕ применять

Модуль — **запланированный проект в стадии каркаса** (решение владельца репозитория, 2026-08-26). Файлы и методы без вызовов вне модуля — намеренная заготовка под этапы 1–5, а не мёртвый код. Аудитам вида ponytail-audit / bloat-review запрещено предлагать или выполнять их удаление:

- `Models/WallReinforcementModels.cs` — DTO `WallGeometryInput`, `VerticalBarPlan`, `HorizontalBarPlan`, `StudPlan`, `StudShape`, `WallReinforcementPlan` (этапы 1–4)
- `Core/WallReinforcementConstants.cs` — константы раскладки + `Ft(mm)` (этапы 2–4)
- `WallReinforcementResult.Cancelled()` и ветка `IsCancelled` в `RevitBIMFusion/Commands/WallReinforcementHandler.cs` — заработают вместе с этапом 5

Правило действует до реализации этапов 1–5; после реализации файлы получают обычных вызывающих.
