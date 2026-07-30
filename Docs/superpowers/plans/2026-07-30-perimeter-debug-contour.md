# Замкнутый debug-контур периметра Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** В debug-режиме соединять существующие красные периметральные линии дополнительными красными `DetailCurve` в замкнутый контур.

**Architecture:** `PerimeterDimensionService.DrawDebugLines` сохранит текущую отрисовку и передаст готовые `DimensionLine` в приватный helper. Helper упорядочит линии по углу середины вокруг общего центра, рассчитает ориентацию с минимальной суммарной длиной стыков и нарисует соединения через `PlanDebugLineHelper.TryDraw`.

**Tech Stack:** C#, .NET/Revit API, `DetailCurve`, `Line`, `ILogger`.

## Global Constraints

- Не менять поиск периметра, production-размеры и room-размеры.
- Все пояснительные комментарии в коде — на русском.
- Все линии создавать на активном виде внутри существующей транзакции.
- При недостаточном наборе линий не создавать частичный контур.

### Task 1: Добавить замыкание красных debug-линий

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs` — debug-отрисовка и приватный helper.

**Interfaces:**
- Consumes: `DimensionChainEvaluation.DimensionLine`, `PlanDebugLineHelper.TryDraw`.
- Produces: дополнительный набор красных `DetailCurve` между соседними линиями и замыкающий отрезок.

- [ ] **Step 1: Собрать готовые линии в `DrawDebugLines`**

Сохранить текущий цикл отрисовки, параллельно добавляя непустые `DimensionLine` в список. После него вызвать `DrawClosedContour` с теми же `doc`, `view`, `_perimeterColor`, `PlanDebugLineHelper.DefaultWeight` и `logger`.

- [ ] **Step 2: Реализовать упорядочивание и соединение**

Добавить приватный метод `DrawClosedContour(Document doc, View view, IReadOnlyList<Line> lines, ILogger? logger)`. При `lines.Count < 2` сразу вернуть `0`. Сначала отсортировать линии по углу середины вокруг среднего центра. Затем динамическим выбором двух ориентаций для каждого сегмента найти минимальную суммарную длину стыков, включая замыкание последнего сегмента с первым. Для каждого стыка вызвать `PlanDebugLineHelper.TryDraw`; нулевые стыки пропускать, а ошибки API обрабатывать существующим helper.

- [ ] **Step 3: Добавить итоговый лог**

Записать одну сводную строку с количеством исходных линий и количеством созданных соединений. Если исходных линий меньше двух, записать debug-сообщение и не создавать частичный контур.

- [ ] **Step 4: Проверить форматирование и сборку**

Запустить `git diff --check`, затем собрать решение конфигурацией `Debug.R19`, чтобы проверить совместимость с Revit API и всеми целевыми проектами.

- [ ] **Step 5: Проверить область изменений GitNexus**

Запустить `detect_changes({ scope: "unstaged", repo: "RevitBIMFusion" })` и убедиться, что затронуты только `PerimeterDimensionService` и ожидаемый debug-поток.
