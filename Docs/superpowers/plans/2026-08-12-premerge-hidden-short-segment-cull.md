# Pre-merge Hidden Short Segment Cull Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans or superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** В `Build` до merge не строить finish-линии из сегментов, которые реально невидимы на виде и короче 1500 мм.

**Architecture:** В проходе `RoomOffsetLineBuilder.Build` перед `TryBuildFinishLine` — проверка `view.IsElementVisibleInView` + длина &lt; `PreMergeHiddenMinLengthMm`. Enum/`Invisible` не трогаем; пост-merge отсев без изменений. `Build` получает `View` из collector.

**Tech Stack:** C#; Revit API; `ViewHelper.IsElementVisibleInView`; Debug.R23.

## Global Constraints

- Spec: `Docs/superpowers/specs/2026-08-12-premerge-hidden-short-segment-cull-design.md`.
- Критерий видимости — **только** `view.IsElementVisibleInView(element)`, не `Weight == Invisible`.
- Отсев: реально скрыт **и** длина в целых мм **строго &lt;** 1500.
- `InvalidElementId` / `GetElement` → null → **не** отсекать этим правилом.
- Реально скрытый ≥ 1500 мм и видимый с весом `Invisible` (нет группы) — остаются.
- Комментарии на русском; `STYLEGUIDE.md`; PolySharp на всех TFM.
- Коммит только по запросу пользователя.
- Перед правкой символов — GitNexus `impact` (upstream); перед коммитом — `detect_changes`.

## File map

| File | Role |
|------|------|
| `AutoDimensionModule/Core/DimensionThresholds.cs` | `PreMergeHiddenMinLengthMm = 1500` |
| `AutoDimensionModule/Services/RoomOffsetLineBuilder.cs` | Отсев в `Build` + `View` в сигнатуре |
| `AutoDimensionModule/Services/RoomBoundaryCollector.cs` | `Build(segments, view, logger)` |
| `Docs/AutoDimension-Rooms.md` | Шаг 8.0 / снятие «отсева до merge нет» для коротких скрытых |
| `AutoDimensionModule/AGENTS.md` | Строки `RoomBoundaryCollector` / `RoomOffsetLineBuilder` / `RoomLineMerger` |

---

### Task 1: Threshold + Build cull + call site + docs

**Files:**

- Modify: `AutoDimensionModule/Core/DimensionThresholds.cs`
- Modify: `AutoDimensionModule/Services/RoomOffsetLineBuilder.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryCollector.cs`
- Modify: `Docs/AutoDimension-Rooms.md`
- Modify: `AutoDimensionModule/AGENTS.md`

**Interfaces:**

- Consumes: `View.IsElementVisibleInView(Element)` (`RevitUtils.Helpers.ViewHelper`); `UnitManager.FootToWholeMm`
- Produces: `RoomOffsetLineBuilder.Build(IReadOnlyList<RoomBoundarySegment> boundaries, View view, ILogger? logger = null)`

- [x] **Step 1: GitNexus impact**
- [x] **Step 2: Add constant**
- [x] **Step 3: Cull in `Build`**
- [x] **Step 4: Update call site**
- [x] **Step 5: Docs**
- [x] **Step 6: Build Debug.R23**
- [ ] **Step 7: Manual check in Revit (DIM.log)**
- [ ] **Step 8: Commit only if user asks**
---

## Spec coverage (self-review)

| Spec requirement | Task |
|------------------|------|
| Cull in Build before merge | Task 1 Step 3 |
| `IsElementVisibleInView` only | Task 1 Step 3 |
| Length &lt; 1500 | Task 1 Steps 2–3 |
| No enum split | Global Constraints |
| Invalid/null element not culled | `IsShortReallyHidden` early returns |
| Long hidden / group-Invisible kept | length ≥ / visible path |
| Docs + DBG counter | Steps 3, 5 |
| Rest of pipeline unchanged | only Build + call site |
