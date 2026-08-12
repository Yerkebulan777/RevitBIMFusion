# Nested Opposite RoomLine Cull Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** После offset отсеять короткую смещённую `RoomLine`, если она параллельна более длинной, ближе 500 мм, со встречной нормалью и целиком вложена по длине.

**Architecture:** Третий проход в `RoomBoundaryFilter.Apply` по списку после 9.3, независимо от `sharedSmall`. Геометрия пары — `AreParallel` + `ProjectInto`; табличный сдвиг заново считается `ResolveRoomOffsetMm`.

**Tech Stack:** C#; Revit API; GeometryUtils; Debug.R23.

## Global Constraints

- Spec: `Docs/superpowers/specs/2026-08-12-nested-opposite-roomline-cull-design.md`.
- Зазор — между уже смещёнными линиями, строго < 500 мм в целых мм.
- Комната пары не важна. Равные длины → больший inward-offset; длины и offset равны → обе остаются.
- Новых типов и предикатов в GeometryUtils нет.
- Комментарии на русском; `STYLEGUIDE.md`; PolySharp на всех TFM.
- Коммит только по запросу пользователя.

## File map

| File | Role |
|------|------|
| `AutoDimensionModule/Core/DimensionThresholds.cs` | `NestedOppositeMaxGapMm = 500` |
| `AutoDimensionModule/Services/RoomBoundaryFilter.cs` | Проход 9.4a + лог |
| `Docs/AutoDimension-Rooms.md` | Шаг 9.4a, таблица порогов, диагностика |
| `AutoDimensionModule/AGENTS.md` | Строка `RoomBoundaryFilter` |
| `Docs/AutoDimension.md` | Упоминание отсева |

---

### Task 1: Filter + threshold + docs

**Files:**

- Modify: `AutoDimensionModule/Core/DimensionThresholds.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryFilter.cs`
- Modify: `Docs/AutoDimension-Rooms.md`
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`

- [x] **Step 1: Add `NestedOppositeMaxGapMm`**
- [x] **Step 2: Implement 9.4a in `RoomBoundaryFilter.Apply`**
- [x] **Step 3: Update docs**
- [x] **Step 4: Build `Debug.R23`**
