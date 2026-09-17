# Раскладка размерного текста — алгоритм

Автоматическое устранение наложений размерного текста на стены, колонны и соседние размерные надписи.

Координация — `DimensionTextLayoutSession` из `PlanDimensionCoordinator`: Create TX запоминает цепочки, после Commit сессия делает snapshot и greedy-поиск, Apply TX только пишет смещённые `TextPosition`. Поиск — greedy по ранжированным слотам (`LabelBatchLayout`). Чистый расчёт не пишет в модель и не идёт внутри открытой транзакции.

```text
TransactionGroup
  Create TX: подготовка DIM_LEADER → Policy → TryCreate
  Snapshot (после Commit): Dimension / Segment → DTO
  Solve (без TX): LabelBatchLayout.Run: классификация → общие индексы статики → порядок подписей → lazy greedy
  Apply TX: запись изменившихся TextPosition
  Assimilate
```

Классификация: Fit / TerminalShort / InnerShort; свободный Long закреплён штатно без видимой выноски. Слоты ранжируются лексикографически: OppositeSide → PhaseB → MovedFit → ближайший ряд → Chebyshev-дистанция → длина выносок → продольный сдвиг. Greedy берёт первый свободный слот каждой подписи (закреплённые Long — раньше остальных). Если места нет — компонента unresolved, подписи остаются на штатной позиции Create (без `ResetTextPosition`).

Правила активации выносок, область типа/экземпляра/сегмента и откат группы (`TransactionGroup`) — [`AutoDimension.md` → «Критично: Revit API раскладки текста»](AutoDimension.md#критичные-требования-revit-api).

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

- `TEXT_SIZE` — в единицах модели; clearance — листовой зазор с каждой стороны: горизонтальный 1 мм, вертикальный 0,5 мм (мм листа × масштаб → футы). Продольный шаг: `Along = proxyWidth / 2`. Поперечный: `RowPitch = 1.5 × proxyHeight`. `TextGlyphMetrics.ShiftSteps` хранит готовые значения.
- Фактический `ValueString`, prefix/suffix/above/below не меняют proxy. Если `TEXT_SIZE` отсутствует, нечисловой или ≤ 0 — расчёт останавливается.
- Точка `TextPosition` — низ середины глифа. Центр рамки: `TextPosition + TextUp × glyphHeight / 2` (`TextUp = BasisZ × Axis`). AABB — `TextOutline.ToOutline` на секущей (`cutZ ± 5` фут). Ось — `VectorHelper.CanonicalPlanAxis` (план X или Y), поэтому конфликт текстов — AABB `LabelBox`, не ориентированный SAT.

Координаты: `u` вдоль линии размера; `v` перпендикулярно (`+v` наружу для периметра, внутрь для помещений).

---

## Snapshot и пакетный жизненный цикл

1. Координатор включает `DIM_LEADER = 1` на типах H/V в Create TX, до snapshot.
2. `CreateDimensionsInOrder` создаёт цепочки и запоминает их (`Remember`). `Sequence` — после сортировки центров по каноническому `Along` на snapshot.
3. После Commit Create сессия читает сегменты (`Snapshot`), вызывает `LabelBatchLayout.Run` вне TX, затем Apply TX пишет только смещённые `TextPosition`. Явный `Document.Regenerate` не вызывается.
4. Чистый поиск получает только числа, рамки и ключи. `Document` / `Dimension` во время `Solve` не читаются.

---

## Классификация и кандидаты

`Fit/Long`: `segmentLength >= proxyWidth + fitClearance`. Остальные — Short. Концы короткой группы — `TerminalShort` (`−U` / `+U`); внутренние — `InnerShort`. Одиночный Short — оба продольных направления. Исходно свободный Long не двигается ради Short.

`LabelCandidates` ранжирует слоты `LabelSearchRange.All`, но материализует `LabelCandidate` по одному. Поиск прекращается на первом допустимом кандидате. Cap 96 считается по кандидатам, прошедшим статические препятствия; заблокированный префикс его не расходует. Короткие конечные выносятся наружу от штатной позиции на W, затем 1,5W, 2W и далее с шагом W/2. Сначала проверяются продольные позиции на штатном ряду, затем поперечные. Каждый поперечный перенос сопровождается продольным: для конечных минимум W, для остальных ±W/2. В пределах стороны и фазы ближние ряды проверяются раньше дальних; шаг рядов остаётся 1,5H уменьшенного proxy.

---

## Greedy

Порядок: закреплённые Long, затем `(ChainId, Sequence)`. Для каждой подписи — первый кандидат, прошедший статические препятствия, `ViolatesChainOrder` и геометрические конфликты. H/V решаются совместно в одном проходе.

Статические `PlanXyIndex` разделяются по экземпляру списка препятствий и переиспользуются при закреплении FIT и greedy-поиске. Результат проверки штатного кандидата кэшируется. Порядок проверяется отдельно среди размещённых подписей той же цепочки, независимо от пересечения рамок. Отдельный incremental `PlanXyIndex` хранит полный `Envelope` выбранных текстов и выносок; запрос расширяется на геометрический допуск, затем вызывается прежний `Conflicts`.

Метрики результата и итогового сообщения: `CandidateCount` — число реально созданных кандидатов, включая штатные и заблокированные; `ObstacleChecks` — точные проверки статических препятствий, включая закрепление FIT; `PlacedConflictChecks` — точные геометрические проверки размещённых подписей; `OversizedObstacleCount` — число крупных препятствий в уникальных статических индексах. Счётчики точных проверок не включают broad-phase сравнения рамок внутри индекса. Крупные объекты остаются в fallback-списке; проверка порядка по одной длинной цепочке по-прежнему может быть квадратичной.

Статусы поиска: `Feasible`, `Unresolved`, `TimeLimit`. Причина отказа — `LabelRejectReason`. Apply: `NotApplied`, `AppliedValidated`, `ApplyFailure`. Успех вида — все целевые компоненты `AppliedValidated`. Неразрешимые остаются на штатной позиции Create (`NotApplied` → Partial). Abort группы — сбой записи `TextPosition` (`AbortGroup`).

Коллизии: AABB текста и выноски (`LabelGeometry`); касание в пределах `GeometryToleranceFt` разрешено. Порядок вдоль цепочки: `u[i] + OrderTolerance ≤ u[j]`. Locked-окружение — только proxy-box.

---

## Бюджеты

Переданный в `LabelBatchLayout.Run` бюджет — wall-clock чистого расчёта (команда передаёт `ViewBudgetMs`). Нулевой бюджет даёт `TimeLimit`. Snapshot Revit и Apply вне этого бюджета. Явный `Regenerate` в раскладке не вызывается.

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
| Нагрузка / эквивалентность прежнему greedy / полнота индекса | `LabelLayoutPerformanceTests` |
| Apply | `LabelApplyTests` |
| Коллизии | `LabelGeometryTests`, `PlanHostObstaclePolicyTests` |

## Визуальная проверка проб (Debug)

На активном плане рисуются рамки в фактических координатах проверки: выбранные — зелёным (11 DIM Place), все отклонённые — оранжевым (11 DIM Reject), включая отказы до успешного размещения, конфликты с соседним текстом и нарушение порядка. DebugRejectedBoxes сохраняет полный список отказов поиска без лимита 8; диагностическая выборка RejectedBoxes для unresolved остаётся ограниченной. При следующем запуске предыдущие Debug-линии очищаются. В Release полный список проб не собирается и линии не создаются.
