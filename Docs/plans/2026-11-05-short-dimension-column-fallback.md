# Short Dimension Column Fallback Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

## Overview

Implement the multi-tiered fallback for short dimension labels adjacent to a moved edge text:

1. **Column (Столбик):** Try stacking over the anchor. If a row is occupied by _own chain's dimension text_, advance higher (`Row + 1`). If blocked by an _external element_ (obstacle, foreign text, out-of-room), the column fails.
2. **Herringbone (Ёлочка):** If the column fails, try herringbone candidates ($\pm AlongPitch$) on the row. If free, place it.
3. **Single Short Dimension (Одиночный короткий размер):** If herringbone fails, fall back to standard single short dimension behavior: try the opposite direction along the line (`row0`, toward the long neighbor) and transverse rows in order of proximity to the default position.

Core principle: _"Суть алгоритма раскладки размерного текста — чтобы текст не уходил слишком далеко от стандартного расположения, если есть рядом свободное место."_

## File Structure

- **Modified:**
  - `Docs/AutoDimension-TextLayout.md`: Document the new fallback contract under "Сосед фактически сдвинутого края".
  - `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`: Update `PlaceLabel` and candidate enumeration to implement the column -> herringbone -> ordinary short fallback.
  - `AutoDimensionModule.Tests/LabelChainEdgeNeighborTests.cs`: Update existing blocked column test and add tests for own-text advancement, foreign element column interruption, and fallback toward the long segment.

---

## Tasks

- [ ] **Task 1: Update Documentation**
  - [ ] Edit `Docs/AutoDimension-TextLayout.md` under section `## Кто куда (короткие)` -> `Сосед фактически сдвинутого края:`.
  - [ ] Replace the old "самостоятельного поиска в другом направлении нет" with the tiered fallback rule:
    1. Столбик: над своим текстом поднимается выше; при коллизии с внешним элементом (препятствие, чужой текст) столбик прекращается.
    2. Ёлочка: смещение $\pm AlongPitch$.
    3. Одиночный короткий размер: поиск в обратную сторону вдоль линии (`row0`, к длинному соседу), затем поперечные ряды по стандартному скорингу.

- [ ] **Task 2: Implement Tiered Fallback in LabelBatchLayout**
  - [ ] In `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`:
    - In `PlaceLabel(Batch batch, int i, PlanXyIndex placed, LabelCandidate? edge)` (or a dedicated helper `PlaceMovedEdgeNeighbor`):
      - Step 1 (Column): Start at `row = Math.Max(1, (edge?.Row ?? 0) + 1)`. Loop while `row <= LabelLayoutConfig.MaxRows`. Generate column candidate `LabelCandidates.CreateColumnCandidate(label, anchor, row)`.
        - If `TryAcceptCandidate(batch, i, candidate, placed)` succeeds -> return (placed in column).
        - If blocked by own chain text (`blocker >= 0 && batch.Labels[blocker].ChainId == batch.Labels[i].ChainId`) -> increment `row++` and continue.
        - If blocked by obstacle, foreign text, or out-of-room -> column failed, break.
      - Step 2 (Herringbone): If column failed, try herringbone candidates `LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row).Skip(1)` on the first available row (`edge.Row + 1`). If `TryAcceptCandidate` succeeds -> return (placed in herringbone).
      - Step 3 (Ordinary Short): If herringbone failed, fall back to `batch.Candidates[i] ?? LabelCandidates.EnumerateCandidates(label, batch.Roles[i], ...)`. Try candidates in order; the first that passes `TryAcceptCandidate` is accepted.
    - Update `EnumeratePlacementCandidates` to yield candidates matching this hierarchy (column -> herringbone -> own candidates) so spatial indexing and candidate reach remain complete.

- [ ] **Task 3: Unit Tests for Tiered Fallback**
  - [ ] In `AutoDimensionModule.Tests/LabelChainEdgeNeighborTests.cs`:
    - Rename and update `BlockedColumnDoesNotSendNeighborBackTowardLongSegment`:
      - Previously asserted `Assert.Null(result.Placements[1])`.
      - Now assert that `result.Placements[1]` is placed (either on `Row 0` along the long segment or on a clear row, without staying unresolved).
    - Add test `ColumnAdvancesHigherOnlyForOwnDimensionText`:
      - When Row 1 has a text from the _same_ chain, Row 2 column is accepted.
      - When Row 1 has a text from an _external_ chain, column stops and falls back.
    - Add test `ForeignBlockerOnColumnRow1FallsBackToLineTowardLongSegment`:
      - Recreate scenario with edge segment, middle short segment (e.g. 300 mm), and long segment (e.g. 5000 mm).
      - Place a foreign text blocker at Row 1 of the column.
      - Verify that the short segment places along the long segment (at Row 0 or Row 1 in the positive direction) instead of jumping to Row 3.

- [ ] **Task 4: Build and Full Test Suite Verification**
  - [ ] Build project with `dotnet build -c "Debug.R23"`.
  - [ ] Run full test suite with `dotnet test ..\AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj`.
  - [ ] Verify all 2639+ tests pass with zero failures.
