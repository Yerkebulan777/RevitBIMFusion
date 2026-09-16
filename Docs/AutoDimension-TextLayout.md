# Раскладка размерного текста — алгоритм

Автоматическое устранение наложений размерного текста на стены, колонны и соседние размерные надписи.

Координация — `DimensionTextLayoutSession` внутри `DimensionPlacement.CreateDimensionsInOrder`. Создание размеров пакетное: окончательная раскладка не фиксируется в цикле `TryCreate`. Поиск — bounded `LabelGroupSolver` (production-solver; OR-Tools/Z3 не подключаются без spike). Чистый расчёт не пишет в модель.

```text
подготовка Revit (DIM_LEADER) → snapshot всех цепочек → метрики/классификация
→ полный пул кандидатов → статический фильтр → граф зависимостей → компоненты
→ greedy baseline / оптимизация → атомарный Apply → проверка фактической геометрии
→ статусы
```

Классификация: Fit / TerminalShort / InnerShort; свободный Long закреплён штатно без видимой выноски. InnerShort — предпочтительные ряды с небольшими продольными сдвигами, противоположная сторона в полном пуле как резерв. TerminalShort — фаза A вдоль `U` (`k × terminalStep`, `k = 1..5`); пять заблокированных шагов A оставляют фазу B в пуле. H/V цепочки решаются совместно по компонентам полного пула.

Выбор внутри компоненты — сначала быстро доказываются две обязательные цели (предпочтительная сторона, затем фаза A), и только после этого оптимизируются остальные лексикографические критерии: сдвинутые незакреплённые Long → макс. поперечный сдвиг → сумма шагов A → длина выносок и продольные сдвиги → занятые ряды коротких групп → `candidateKey`. Предпочтительная сторона важнее фазы A. Статус поиска отделён от Apply. Тайм-аут до feasible не доказывает невозможность. Резерв или фаза B без доказательства целей 1–2 помечаются `PreferencesUnproven` и не считаются полным успехом вида; найденное решение без opposite side и без фазы B не получает этот флаг, даже если дальнейшая оптимизация остановилась по времени. Компонента больше `SmallGroupSize` не ставит `provenPrefix = 0` безусловно: статус берётся из окон поиска и статической недоступности preferred/Phase A.

Правила активации выносок, область типа/экземпляра/сегмента и отмена компоненты (`SubTransaction`) — [`AutoDimension.md` → «Критично: Revit API раскладки текста»](AutoDimension.md#критичные-требования-revit-api). Long без видимой выноски: штатная позиция при общем `DIM_LEADER` типа; `HasLeader` у цепочки не вызывается.

Коэффициенты, шаги, допуски и бюджеты — `LabelLayoutConfig`.

---

## Аналитический габарит текста

Revit API не предоставляет точный bounding box размерного текста. Целевой габарит — нормализованный proxy без измерения фактической строки (`DimensionTextGlyphs.Resolve` → `LabelLayoutConfig.CreateMetrics`). Сохраняемые подписи окружения берут тот же путь через `DimensionLabelMetrics`.

```text
glyphHeight = TEXT_SIZE × view.Scale
glyphWidth  = glyphHeight × FontAspectRatio × 3.5
proxyWidth  = glyphWidth + 2 × horizontalClearance
proxyHeight = glyphHeight + 2 × verticalClearance
```

- `TEXT_SIZE` — в единицах модели; clearance — листовой зазор с каждой стороны (мм листа × масштаб → футы). Коэффициенты и допуски — `LabelLayoutConfig` (`FontAspectRatio` = 0.75, `SampleCharCount` = 3.5, `HorizontalClearanceSheetMm` / `VerticalClearanceSheetMm` = 1).
- Фактический `ValueString`, prefix/suffix/above/below не меняют ширину и высоту proxy. Если `TEXT_SIZE` отсутствует, нечисловой или ≤ 0 — расчёт останавливается с диагностикой.
- Точка `TextPosition` — низ середины глифа. Центр рамки: `TextPosition + TextUp × glyphHeight / 2` (`TextUp = BasisZ × Axis`; предпочтительная сторона `V` текст не переворачивает). `BottomOffset` = вертикальный clearance. Proxy уже включает зазор: повторно раздувать рамки на тот же clearance нельзя.
- AABB — `TextOutline.ToOutline` на секущей плоскости плана (`cutZ ± 5` фут).

Координаты:
- `u` — вдоль линии размера;
- `v` — перпендикулярно линии (`v = 0` — на линии). Знак `+v` направлен **наружу** для периметра и **внутрь** для помещений.

---

## Snapshot и пакетный жизненный цикл

1. Координатор включает `DIM_LEADER = 1` на типах H/V до snapshot (`TextShiftHelper.TryEnableTypeLeader`). `TextPosition` на этом шаге не пишется.
2. `CreateDimensionsInOrder` создаёт все целевые цепочки, читает сегменты (`TryReadLayoutSegments`) и копит их в сессии (`Place`).
3. `Complete` собирает неизменяемый snapshot: стабильные ключи (`UniqueId` источника + геометрия + индекс сегмента после канонической сортировки; `chainKey:sequence`, не индекс массива и не свежий ElementId), штатная геометрия, метрики, препятствия стен/колонн и locked-текстов.
4. Чистый поиск (`LabelBatchLayout.Run`) получает только числа, рамки, отрезки и ключи. `Document` / `Dimension` / транзакции остаются в сессии.
5. Apply пишет выбранные позиции по компонентам. Неразрешённые тексты остаются в исходных (учтённых в графе) позициях — это не допустимый fallback.

---

## Классификация и кандидаты

`Fit/Long`: `segmentLength >= proxyWidth + fitClearance`; равенство порогу — Long. Остальные — Short. Короткая группа — максимальная непрерывная последовательность Short в одной цепочке; Long её разделяет.

- Концы короткой группы из двух и более Short — `TerminalShort` с уходом `−U` / `+U`; внутренние — `InnerShort`.
- Один Short на конце цепочки уходит наружу; одиночный Short внутри цепочки или единственный сегмент — оба продольных направления.
- Исходно свободный Long закреплён штатно без видимой выноски и не двигается ради Short.

Полный ограниченный пул строится сразу, включая резервную сторону и фазу B. Предпочтительное подмножество (16 активных кандидатов) ищется первым; расширение до полного пула (48) — только после доказанной недопустимости, не по тайм-ауту. Компонента больше `SmallGroupSize` (24) не идёт в полный solver: локальное улучшение окнами по 24 текста, 1–2 прохода.

---

## Граф, baseline и поиск

Вершина — текст. Ребро — конфликт любой пары из полных пулов, порядок `U` (`i < j ⇒ u[i] + orderTolerance ≤ u[j]`) или общее состояние leader. Исходная геометрия участвует даже если недопустима: unresolved оригинал блокирует чужой кандидат. H/V у угла образуют одну компоненту. Независимые тексты и закреплённые Long solver не требуют.

Порядок внутри компоненты:

1. Допустимый greedy baseline (hint для solver). Возвращаемая раскладка не хуже этого baseline для того же пула.
2. Bounded search: proof целей 1–2 (OppositeSide = 0, затем PhaseB = 0) с ранней остановкой при найденном feasible; оставшийся бюджет — полная лексикографическая оптимизация в доказанном префиксе. Оптимальность относится к использованному пулу и компоненте, не к глобальному оптимуму вида.
3. Статусы поиска: `Optimal`, `Feasible`, `FeasibleTimeLimited`, `UnresolvedCandidateSet`, `UnresolvedTimeLimit`, `UnresolvedResourceLimit`, `UnresolvedSearch`, `InvalidInput`. `LabelBatchLayout.Run` протаскивает статус solver в `LabelComponentPlan.SearchStatus` (не затирает в `Feasible` / `UnresolvedSearch`). При `PreferencesUnproven` в отчёт входят ключи подписей компоненты, `SearchStatus`, размер, `VisitedNodes`, лимит времени/ресурсов, OppositeSide/PhaseB, `ProvenObjectivePrefix` и причина.
4. Apply: `NotApplied`, `AppliedValidated`, `ApplyFailure`. Успех вида — только `AppliedValidated` всех целевых компонент без `PreferencesUnproven` и без непроверенного пути выноски. Смешанный `ApplyFailure` после успешных компонент — Partial, внешняя TX не откатывается. Abort внешней TX — только `RestoreFailed` / конфликт между компонентами. Фактический путь выноски API на цепочке не подтверждён: после regen читается `TextPosition`; прогноз полки не подменяется; статус «путь выноски не проверен».

Поиск ничего не пишет в модель. Компонента применяется целиком во вложенном `TrySubTransaction`, затем проверяется по фактической геометрии (`ApplyToleranceFt` = 1e-4 фут). Отказ откатывает компоненту к snapshot. Сбой восстановления или неожиданная зависимость между компонентами отменяют охватывающую TX размеров.

---

## Препятствия и коллизии

Позиция недопустима, если ориентированная рамка или выноска пересекается (`LabelGeometry`; broad phase — `LabelSpatialIndex` по AABB):
- внутренности proxy-box разных текстов;
- статика: учитываемые стены/колонны (`LineDimensionWitness.IncludesHost` — ось строго параллельна или перпендикулярна линии) и тексты заблокированных существующих размеров;
- чужая выноска через proxy-box;
- пересечения и коллинеарные наложения чужих выносок.

Касание уже расширенных рамок разрешено в пределах `GeometryToleranceFt` (1e-9). Порядок вдоль цепочки: `u[i] + OrderToleranceSheetMm ≤ u[j]` (`OrderTolerance` в футах модели с масштаба вида). Общая точка привязки двух выносок (начало на сегменте) не запрещает пару. Leader ↔ wall/column и пересечения с размерными линиями сегментов в этой версии не входят в обязательную модель.

AABB — только broad phase и `TextOutline.ToOutline`. Финальный конфликт текстов — ориентированный `LabelQuad` (SAT), не AABB повёрнутой рамки.

Locked-окружение: proxy-box сохраняемых подписей. Путь выноски locked-цепочки API не подтверждён — вымышленный elbow не строится.

---

## Бюджеты и воспроизводимость

Значения — `LabelLayoutConfig`. Это рабочие лимиты первого прохода, не гарантия времени на произвольном виде.

| Параметр | Значение | Роль |
|---|---|---|
| `InitialCandidates` / `ExpandedCandidates` | 16 / 48 | предпочтительный / полный пул на текст |
| `SmallGroupSize` | 24 | малая компонента для полного поиска |
| `ComponentBudgetMs` / `ViewBudgetMs` | 30 / 500 | мягкий wall-clock бюджет компоненты / вида |
| `NodeLimit` | 100_000 | предел узлов solver |
| `MaxPreparationChecks` | 1_000_000 | предел проверок при фильтре пула и сборке графа |
| матрица совместимости | `count × 48 × count` | пары кандидатов; для малой группы `≤ 24 × 48 × 24` |

Достижение лимита даёт `UnresolvedResourceLimit` / `UnresolvedTimeLimit` / `FeasibleTimeLimited`, а не доказанную невозможность. Проверки коллизий не пропускаются.

**Воспроизводимый режим (тесты с достаточным бюджетом):** каноническая сортировка (`Origin.X`, `Origin.Y`, `Id`), стабильные ключи, детерминированный solver без случайности. Перестановка входных коллекций сохраняет геометрический результат.

**Интерактивный режим (команда на виде):** аварийный wall-clock deadline. Геометрическая допустимость сохраняется; строгая повторяемость при остановке по времени не обещается. Отдельного config-флага режима нет: команда всегда идёт с wall-clock бюджетом.

---

## Обязательные сценарии

Чистая геометрия и поиск проверяются без Revit. Apply / регенерация / native leader — только на хосте.

| Область | Подтверждение |
|---|---|
| Метрики | `LabelLayoutMetricsTests`, `DimensionTextOutlineTests` |
| Классификация | `LabelClassifierTests` |
| Long | `LabelBatchLayoutTests.FreeLongStays…`, `ConflictingLongMayLeaveStaff` |
| TerminalShort | `LabelTerminalShortTests` |
| Приоритеты | `LabelGroupSolverTests.SolvePrefersPreferredSideOverPhaseA`, `SolveTimeoutWithReserveMarksPreferencesUnproven`, `SolveTimeoutAfterPreferredAndPhaseADoesNotMarkPreferencesUnproven`, `SolveTimeoutWithPhaseBMarksPreferencesUnproven`, `SolveProvenPhaseAImpossibleAllowsPhaseBWithoutPreferencesUnproven`; большая компонента — `LabelBatchLayoutTests.LargeComponentDoesNotMarkPreferencesUnprovenWhenPreferredIsImpossible` |
| Порядок | `ShortRunIsCompletelyCollisionFree` (2, 5, 12); `SolveTwentyFourShortsKeepsCanonicalOrder`; `SolverRejectsSwappedAlongOrderWithoutBoxOverlap` |
| Совместность | `PerpendicularCornerIsSolvedTogether`, `GreedyDeadEndStillFindsKnownPoolSolution`, `ChainOrderJoinsTextsWithoutEnvelopeOverlap` |
| Apply (чистая модель) | `LabelApplyTests` — ключи, отказ середины, путь leader, restore, смешанный ApplyFailure, непроверенный путь выноски, `PreferencesUnproven`, финальный конфликт компонент |
| Коллизии | `LabelGeometryTests` (касание, OBB, `OrderTolerance`), `LabelGroupSolverTests` (`Conflicts*`, `SegmentHitsBox*`), `PlanHostObstaclePolicyTests` |
| Неразрешимость | пустой/несовместимый пул, `UnresolvedOriginalGeometryBlocksOverlappingNeighbor`, `SolveZeroBudget*`, `SolveNodeLimitBoundsSearchDeterministically` |
| Оптимизация | `SolveMatchesExhaustiveSearchForSmallDeterministicGroups`, `SolveZeroBudgetRetainsValidIncumbentWithoutClaimingOptimality` |
| Apply (чистая модель) | `LabelApplyTests` — ключи, отказ середины, путь leader, restore, смешанный ApplyFailure, непроверенный путь выноски, `PreferencesUnproven`, финальный конфликт компонент |
| Повторяемость | `InputOrderDoesNotChangeSparsePositions`, `InputOrderDoesNotChangeJointShortGeometry` |
| Нагрузка | `ThousandSparseLabelsNeedNoSearch`; `DenseIndependentGroupsStayWithinBudget`; `PathologicalComponentIsBoundedByBudgetAndPairs` |
| Apply / регенерация / native leader на хосте | **не проверено** — см. протокол ниже |

---

## Протокол host-проверки

Revit на машине агента при закрытии тикета 08 недоступен. Сборка и unit-тесты не подтверждают Revit API.

Непроверенные обязательные условия (частичная готовность, не завершённая реализация на хосте):

| Сценарий | Что должно наблюдаться | Факт |
|---|---|---|
| Apply компоненты | запись `TextPosition` после `DIM_LEADER = 1` / `HasLeader` на одиночном размере; регенерация; фактическая геометрия в `ApplyToleranceFt` | не выполнялся |
| Откат компоненты | отказ середины / изменённый путь leader → `SubTransaction` RollBack, snapshot восстановлен | не выполнялся |
| Сбой восстановления | охватывающая TX размеров откатывается, пользователь видит отказ, не тихий `Success` | не выполнялся |
| Native leader смешанной цепочки | Long без видимой выноски при общем `DIM_LEADER`; Short с выноской; путь полки | не выполнялся |
| Фактический путь выноски после regen | `TextPosition` и путь полки совпадают с прогнозом в `ApplyToleranceFt` | не выполнялся — API полки на цепочке не подтверждён; unit-тесты фиксируют «путь не проверен», без фейкового elbow |
| Locked-выноски окружения | сохраняемые подписи и их выноски в коллизиях | не выполнялся — в окружение входят только proxy-box |
| Подготовка `DIM_LEADER` 0→1 | сохраняемые locked-размеры не сдвигают `TextPosition` непредусмотренно | не выполнялся |

Шаблон записи, когда хост доступен: Revit-версия, типы размеров H/V, масштаб вида, сценарий, фактический результат. Если наблюдается сдвиг сохраняемых текстов или нативный путь полки на цепочке — остановить и описать факт, не обходить догадкой.
