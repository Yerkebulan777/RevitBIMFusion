# Раскладка размерного текста — алгоритм

Автоматическое устранение наложений размерного текста на стены, колонны и соседние размерные надписи.

Координация — `DimensionTextLayoutSession` внутри `DimensionPlacement.CreateDimensionsInOrder`. Создание размеров пакетное: окончательная раскладка не фиксируется в цикле `TryCreate`. Поиск — greedy по ранжированным слотам (`LabelBatchLayout`). Чистый расчёт не пишет в модель.

```text
подготовка Revit (DIM_LEADER) → snapshot всех цепочек → метрики/классификация
→ один пул слотов → фильтр препятствий → greedy → атомарный Apply → проверка фактической геометрии
```

Классификация: Fit / TerminalShort / InnerShort; свободный Long закреплён штатно без видимой выноски. Слоты ранжируются лексикографически: OppositeSide → PhaseB → MovedFit → Chebyshev-дистанция → длина выносок → продольный сдвиг. Greedy берёт первый свободный слот каждой подписи (закреплённые Long — раньше остальных). Если места нет — компонента unresolved, сессия делает `ResetTextPosition`.

Правила активации выносок, область типа/экземпляра/сегмента и отмена компоненты (`SubTransaction`) — [`AutoDimension.md` → «Критично: Revit API раскладки текста»](AutoDimension.md#критичные-требования-revit-api).

Коэффициенты, шаги, допуски и бюджет — `LabelLayoutConfig`. Пул — `LabelSearchRange.All` (`MaxSearchSteps` = 7, cap 96).

---

## Аналитический габарит текста

Revit API не предоставляет точный bounding box размерного текста. Целевой габарит — нормализованный proxy без измерения фактической строки (`TEXT_SIZE × scale` → `LabelLayoutConfig.CreateMetrics` в сессии и `ExistingLinearDimensionPolicy`). Сохраняемые подписи окружения кэшируются по типу размера.

```text
glyphHeight = TEXT_SIZE × view.Scale
glyphWidth  = glyphHeight × FontAspectRatio × 3.5
proxyWidth  = glyphWidth + 2 × horizontalClearance
proxyHeight = glyphHeight + 2 × verticalClearance
```

- `TEXT_SIZE` — в единицах модели; clearance — листовой зазор с каждой стороны (мм листа × масштаб → футы). Продольный шаг: `Along = proxyWidth / 2`. Поперечный: `RowPitch = 1.5 × proxyHeight`. `TextGlyphMetrics.ShiftSteps` хранит готовые значения.
- Фактический `ValueString`, prefix/suffix/above/below не меняют proxy. Если `TEXT_SIZE` отсутствует, нечисловой или ≤ 0 — расчёт останавливается.
- Точка `TextPosition` — низ середины глифа. Центр рамки: `TextPosition + TextUp × glyphHeight / 2` (`TextUp = BasisZ × Axis`). AABB — `TextOutline.ToOutline` на секущей (`cutZ ± 5` фут). Ось — `VectorHelper.CanonicalPlanAxis` (план X или Y), поэтому конфликт текстов — AABB `LabelBox`, не ориентированный SAT.

Координаты: `u` вдоль линии размера; `v` перпендикулярно (`+v` наружу для периметра, внутрь для помещений).

---

## Snapshot и пакетный жизненный цикл

1. Координатор включает `DIM_LEADER = 1` на типах H/V до snapshot.
2. `CreateDimensionsInOrder` создаёт цепочки, читает сегменты и копит их в сессии (`Place`). `Sequence` — после сортировки центров по каноническому `Along`.
3. `Complete` вызывает `LabelBatchLayout.Run`, затем Apply по компонентам: размещённые — запись во вложенном `TrySubTransaction`; неразрешимые — `TryResetTextPosition` + `Regenerate`.
4. Чистый поиск получает только числа, рамки и ключи. `Document` / `Dimension` остаются в сессии.

---

## Классификация и кандидаты

`Fit/Long`: `segmentLength >= proxyWidth + fitClearance`. Остальные — Short. Концы короткой группы — `TerminalShort` (`−U` / `+U`); внутренние — `InnerShort`. Одиночный Short — оба продольных направления. Исходно свободный Long не двигается ради Short.

`LabelCandidates` строит слоты `LabelSearchRange.All` и отдаёт Top-K, свободные от статических препятствий. Cap не тратится на заблокированный префикс.

---

## Greedy

Порядок: закреплённые Long, затем `(ChainId, Sequence)`. Для каждой подписи — первый кандидат пула, который не `LabelGeometry.Blocks` уже выбранных. H/V решаются совместно в одном проходе.

Статусы поиска: `Feasible`, `Unresolved`, `TimeLimit`. Причина отказа — `LabelRejectReason`. Apply: `NotApplied`, `AppliedValidated`, `ApplyFailure`, `ResetToStaff`. Успех вида — все целевые компоненты `AppliedValidated`. Успешный reset — Partial. Abort внешней TX — только `RestoreFailed` / конфликт между компонентами / сбой reset.

Коллизии: AABB текста и выноски (`LabelGeometry`); касание в пределах `GeometryToleranceFt` разрешено. Порядок вдоль цепочки: `u[i] + OrderTolerance ≤ u[j]`. Locked-окружение — только proxy-box.

---

## Бюджеты

Переданный в `LabelBatchLayout.Run` бюджет — wall-clock чистого расчёта (команда передаёт `ViewBudgetMs`). Нулевой бюджет даёт `TimeLimit`. Snapshot Revit, Apply и `Regenerate` вне этого бюджета.

| Параметр | Значение | Роль |
|---|---|---|
| `MaxCandidatesPerLabel` | 96 | потолок кандидатов на текст |
| `MaxSearchSteps` | 7 | ряды и продольные шаги |
| `ViewBudgetMs` | 500 | бюджет вида |
| `MaxPreparationChecks` | 1_000_000 | лимит проверок препятствий |

---

## Тесты

| Тема | Где |
|---|---|
| Метрики proxy | `LabelLayoutMetricsTests` |
| Классификация | `LabelClassifierTests` |
| Пул слотов | `LabelCandidatesPoolTests` |
| Greedy / audit | `LabelLayoutAuditTests`, `LabelBatchLayoutTests`, `LabelTerminalShortTests` |
| Apply | `LabelApplyTests` |
| Коллизии | `LabelGeometryTests`, `PlanHostObstaclePolicyTests` |
