# Раскладка размерного текста — алгоритм

Автоматическое устранение наложений размерного текста на стены, колонны и соседние размерные надписи.

Координация — `DimensionTextLayoutSession` внутри `DimensionPlacement.CreateDimensionsInOrder`. Создание размеров пакетное: окончательная раскладка не фиксируется в цикле `TryCreate`. Поиск — bounded `LabelGroupSolver` (production-solver; OR-Tools/Z3 не подключаются без spike). Чистый расчёт не пишет в модель.

```text
подготовка Revit (DIM_LEADER) → snapshot всех цепочек → метрики/классификация
→ ранжированные слоты стадии → lazy-геометрия / статический фильтр → граф зависимостей → компоненты
→ greedy baseline / оптимизация → атомарный Apply → проверка фактической геометрии
→ статусы
```

Классификация: Fit / TerminalShort / InnerShort; свободный Long закреплён штатно без видимой выноски. InnerShort — предпочтительные ряды с небольшими продольными сдвигами, противоположная сторона в полном пуле как резерв. TerminalShort — фаза A вдоль `U` (`k × terminalStep`); фаза B — те же наружные шаги на поперечных рядах, без `k = 0`. В Standard обе фазы используют `k = 1..5`, в Recovery и Wide — `1..7`. Начальный terminal только `−U`, конечный только `+U`; исключение — одиночный Short с `AlongEscape.Both`. Пять заблокированных шагов A оставляют фазу B в пуле. H/V цепочки решаются совместно по компонентам полного пула.

Выбор внутри компоненты — сначала быстро доказываются две обязательные цели (предпочтительная сторона, затем фаза A), и только после этого оптимизируются остальные лексикографические критерии: `Unresolved` → `OppositeSide` → `PhaseB` → `MovedFit` → `MaxDistanceFromDefault` → `TotalDistanceFromDefault` → длина выносок → продольные сдвиги → занятые пары `(Side, Row)` → `candidateKey`. Близость: `distance = max(|along|/AlongStep, |normal|/RowPitch)`. Сначала минимакс удаления, затем сумма. Предпочтительная сторона важнее фазы A. Статус поиска отделён от Apply. Тайм-аут до feasible не доказывает невозможность. Резерв или фаза B без доказательства целей 1–2 помечаются `PreferencesUnproven` и не считаются полным успехом вида; найденное решение без opposite side и без фазы B не получает этот флаг, даже если дальнейшая оптимизация остановилась по времени. Компонента больше `SmallGroupSize` требует полного greedy-seed всей компоненты до локальных окон; без seed до лимита — `UnresolvedTimeLimit` / `UnresolvedResourceLimit`, не `Feasible`. После склейки окон — повторная глобальная проверка `Blocks`. `UnresolvedCandidateSet` — только после исчерпывающего поиска текущего полного пула. Причина отказа — `LabelRejectReason` (`NoCandidate` / `ObstacleBlocked` / `PairConflict` / `OrderConstraint` / `TimeLimit` / `NodeLimit` / `CandidateLimit` / `ApplyMismatch` / `RevitWriteFailure`), не голый `false`.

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

- `TEXT_SIZE` — в единицах модели; clearance — листовой зазор с каждой стороны (мм листа × масштаб → футы). Коэффициенты и допуски — `LabelLayoutConfig` (`FontAspectRatio` = 0.75, `SampleCharCount` = 3.5, `HorizontalClearanceSheetMm` / `VerticalClearanceSheetMm` = 1). Продольный шаг одинаков для TerminalShort и InnerShort/Long: `TerminalAlong = InnerAlong = proxyWidth / 2` (`AlongStepWidthFactor = 0.5`), без дополнительного продольного зазора. W и H — ширина и высота рамки с clearance. Поперечный шаг — `RowPitch = 1.5 × proxyHeight` (`RowPitchHeightFactor`), зазор между рамками соседних рядов — `0.5 × proxyHeight`. `TextGlyphMetrics.ShiftSteps` хранит неизменяемые готовые значения, вычисленные при создании метрик; `DimensionLabelMetrics` кэширует их по типу размера на проход вида. Сессия передаёт готовые шаги в `LayoutLabel`, включая `TerminalAlongStep`: перебор кандидатов не вычисляет их заново.
- Фактический `ValueString`, prefix/suffix/above/below не меняют ширину и высоту proxy. Если `TEXT_SIZE` отсутствует, нечисловой или ≤ 0 — расчёт останавливается с диагностикой.
- Точка `TextPosition` — низ середины глифа. Центр рамки: `TextPosition + TextUp × glyphHeight / 2` (`TextUp = BasisZ × Axis`; предпочтительная сторона `V` текст не переворачивает). `BottomOffset` = вертикальный clearance. Proxy уже включает зазор: повторно раздувать рамки на тот же clearance нельзя.
- AABB — `TextOutline.ToOutline` на секущей плоскости плана (`cutZ ± 5` фут).

Координаты:
- `u` — вдоль линии размера;
- `v` — перпендикулярно линии (`v = 0` — на линии). Знак `+v` направлен **наружу** для периметра и **внутрь** для помещений.

---

## Snapshot и пакетный жизненный цикл

1. Координатор включает `DIM_LEADER = 1` на типах H/V до snapshot (`TextShiftHelper.TryEnableTypeLeader`). `TextPosition` на этом шаге не пишется.
2. `CreateDimensionsInOrder` создаёт все целевые цепочки, читает сегменты (`TryReadLayoutSegments`) и копит их в сессии (`Place`). Перед `LayoutLabel` пары сегмент/handle сортируются по проекции центра на канонический `Along`; `Sequence` назначается после этой сортировки. Сортировки tie-break — `ChainKey` / `Sequence` / `TextKey`, не `_pending.Count` и не transient `Id`.
3. `Complete` собирает неизменяемый snapshot: стабильные ключи (`UniqueId` источника + геометрия + индекс сегмента после канонической сортировки; `chainKey:sequence`, не индекс массива и не свежий ElementId), штатная геометрия, метрики, препятствия стен/колонн и locked-текстов.
4. Чистый поиск (`LabelBatchLayout.Run`) получает только числа, рамки, отрезки и ключи. `Document` / `Dimension` / транзакции остаются в сессии.
5. Apply пишет выбранные позиции по компонентам. Если после быстрого поиска и recovery-расширения компонента всё ещё без допустимого размещения, сессия вызывает `TextShiftHelper.TryResetTextPosition`, `Document.Regenerate()` и перечитывает `TextPosition`. Сбой reset — ошибка восстановления, не успешный fallback. Сохранение snapshot без reset не является итогом.

---

## Классификация и кандидаты

`Fit/Long`: `segmentLength >= proxyWidth + fitClearance`; равенство порогу — Long. Остальные — Short. Короткая группа — максимальная непрерывная последовательность Short в одной цепочке; Long её разделяет.

- Концы короткой группы из двух и более Short — `TerminalShort` с уходом `−U` / `+U`; внутренние — `InnerShort`.
- Один Short на конце цепочки уходит наружу; одиночный Short внутри цепочки или единственный сегмент — оба продольных направления.
- Исходно свободный Long закреплён штатно без видимой выноски и не двигается ради Short.

Источник слотов стадии включает резервную сторону и фазу B. Дешёвые слоты ранжируются той же лексикографической стоимостью, что и solver; геометрия создаётся лениво до получения `CandidateCap` **свободных от статических препятствий** кандидатов либо исчерпания источника. Заблокированный префикс не расходует cap. Геометрия и результаты фильтра, включая отказы, переиспользуются на следующих стадиях; будущие слоты заранее не материализуются. Предпочтительное подмножество (первые 16 после сортировки) ищется первым; расширение до полного пула (48) — после `UnresolvedCandidateSet` **и** после `UnresolvedTimeLimit` / `UnresolvedResourceLimit` / `UnresolvedSearch` (лимит не доказывает отсутствие места). `LabelBatchLayout.Run` идёт по `LabelSearchRange.Stages` (Standard → Recovery → Wide): все стадии делят один wall-clock deadline и общий лимит проверок; следующие стадии материализуют только новые слоты незакреплённых подписей (уже проверенные кандидаты не гоняются через `IntersectsObstacle`) и заново строят связи и компоненты. Расширение — восстановление допустимости, **не глобальная оптимизация между стадиями**. Полный feasible результат Standard завершает проход, даже если Recovery содержит более дальний PreferredSide вместо OppositeSide или Phase A вместо Phase B. Уже решённая компонента не переоптимизируется, пока расширение не объединит её с нерешённой. Wide запускается только при оставшихся нерешённых подписях и ненулевом остатке deadline. Компонента больше `SmallGroupSize` (24) не идёт в полный solver: сначала полный greedy-seed всей компоненты, затем локальное улучшение окнами по 24 текста, 1–2 прохода; окно принимается, только если глобальный `Cost` не хуже seed. Без полного seed до лимита — `UnresolvedTimeLimit` / `UnresolvedResourceLimit`, затем следующая стадия; после исчерпания Stages — `ResetTextPosition`.

---

## Граф, baseline и поиск

Вершина — текст. Компоненты собирает `LabelLayoutGroups`: ребро — конфликт любой пары из полных пулов (`LabelGeometry.Blocks`: ориентированная геометрия, выноски, порядок `U`), либо нарушение порядка между крайними along-позициями одной цепочки с тем же `max(OrderTolerance)` и `GeometryToleranceFt`, что в `ViolatesChainOrder`. Непересекающиеся диапазоны тоже связываются при недостаточном зазоре или обратном `Sequence`; ровно допустимый зазор связь не создаёт. AABB envelope кандидата — только broad-phase: пересечение envelope без реального `Blocks` компоненты не склеивает. Исходная геометрия участвует даже если недопустима: unresolved оригинал блокирует чужой кандидат. H/V у угла образуют одну компоненту. Независимые тексты и закреплённые Long solver не требуют.

Порядок внутри компоненты:

1. Допустимый greedy baseline (hint для solver). Baseline и доказательство оптимальности относятся к фактически переданному solver подмножеству; найденный feasible результат первых 16 кандидатов не сравнивается с optimum расширенного пула.
2. Bounded search: proof целей 1–2 (OppositeSide = 0, затем PhaseB = 0) с ранней остановкой при найденном feasible; оставшийся бюджет — полная лексикографическая оптимизация в доказанном префиксе. `Optimal` означает исчерпывающее доказательство только для переданного solver пула данной компоненты (в том числе первого подмножества из 16). Он не доказывает optimum полного источника слотов, Recovery/Wide или вида. `ProvenObjectivePrefix` и `PreferencesUnproven` имеют ту же область действия.
3. Статусы поиска: `Optimal`, `Feasible`, `FeasibleTimeLimited`, `UnresolvedCandidateSet`, `UnresolvedTimeLimit`, `UnresolvedResourceLimit`, `UnresolvedSearch`, `InvalidInput`. `LabelBatchLayout.Run` протаскивает статус solver в `LabelComponentPlan.SearchStatus` (не затирает в `Feasible` / `UnresolvedSearch`). При `PreferencesUnproven` в отчёт входят ключи подписей компоненты, `SearchStatus`, размер, `VisitedNodes`, лимит времени/ресурсов, OppositeSide/PhaseB, `ProvenObjectivePrefix` и причина.
4. Apply: `NotApplied`, `AppliedValidated`, `ApplyFailure`, `ResetToStaff`. Успех вида — только `AppliedValidated` всех целевых компонент без `PreferencesUnproven`. Успешный reset — Partial с сообщением о сбросе в штатное положение Revit, `UnresolvedCount` не включает сброшенные подписи. Смешанный `ApplyFailure` после успешных компонент — Partial, внешняя TX не откатывается. Abort внешней TX — только `RestoreFailed` / конфликт между компонентами / сбой reset. `DimensionResult.Partial` имеет `IsSuccess = true`, поэтому команда ленты возвращает `Result.Succeeded` без error report; `Result.Failed` только при `Failure`. После regen читается `TextPosition`. `LeaderPathVerified` только если elbow и end переданы в `ObserveActual`. Иначе прогноз полки не считается post-Apply геометрией, проверяется известное (`TextPosition`); флаг остаётся в диагностике и не переводит вид в Partial.

Поиск ничего не пишет в модель. Компонента применяется целиком во вложенном `TrySubTransaction`, затем проверяется по фактической геометрии (`ApplyToleranceFt` = 1e-4 фут). Отказ откатывает компоненту к snapshot. Сбой восстановления или неожиданная зависимость между компонентами отменяют охватывающую TX размеров.

---

## Ограничение дальности и сборка групп

Максимальное смещение от штатной позиции — 7 шагов вдоль и 7 рядов поперёк, в локальных осях текста. Продольный шаг и высота ряда по-прежнему зависят от proxy-габарита и масштаба вида; это не 7 мм. Допустимые направления TerminalShort сохраняются. Standard остаётся прежним: 6 рядов, terminal-фаза B до 3 рядов, 5 продольных шагов. Recovery расширяет обычные тексты до 7 рядов, terminal до 6 рядов и 7 шагов; Wide добавляет terminal-ряд 7 и расширяет cap до 96. Дальше поиск не идёт: если мест нет, действует существующий контракт unresolved / reset, коллизии не разрешаются ради размещения.

Для Wide число исходных слотов Fit ограничено 43 (было 73), TerminalShort с двумя продольными направлениями — 112 (было 240). Фильтр по статическим препятствиям по-прежнему читает слоты после первых 96, пока не наберёт 96 свободных либо не исчерпает источник.

Grouping за один проход проверяет общий envelope текста против уже добавленных соседей, затем добавляет текст в индекс. Отдельного массива envelope и повторного прохода нет; штатный fallback входит в общий envelope. Пересечение этих областей только отбирает соседние тексты: связь добавляется после точного `Blocks` хотя бы одной пары кандидатов. После первой конфликтующей пары сравнение пулов прекращается; уже соединённые компоненты повторно не проверяются. Отдельный проход chain-order сохраняет зависимости текстов даже без пересечения envelope. Пары с непересекающимися индивидуальными envelope отбрасываются до точной проверки и не расходуют лимит проверок, но учитывают deadline; точные проверки расходуют общий бюджет подготовки; геометрические допуски, solver и Apply не изменены.

`LabelLayoutOptimizationTests` проверяет обе ориентации, границу 7/8, совпадение компонент с полным графом `Blocks` на 60 seeded наборах и большие независимые пулы. Замер Debug/net8, один процесс тестов, одинаковые пулы по 96 кандидатов до и после изменения: 500 текстов в 50 группах по 10 — примерно 2,4 с → 9 мс после прогрева; выделение памяти этапа — 15,8 → 0,83 МБ. Это синтетический замер только группировки, без генерации кандидатов, solver, Revit API и регенерации.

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

Значения — `LabelLayoutConfig`. Переданный в `LabelBatchLayout.Run` бюджет задаёт единый мягкий wall-clock deadline чистого расчёта: подготовка, фильтрация, grouping, greedy, solver и Recovery/Wide. Команда передаёт `ViewBudgetMs`. Время подготовки уменьшает остаток поиска. Нулевой бюджет запрещает recovery; завершённые независимые компоненты сохраняются. Проверки кооперативные (в grouping — каждые 256 обращений): текущая операция, финальная проверка безопасности и формирование отчёта могут выйти за deadline. Snapshot Revit, Apply, `Regenerate` и восстановление транзакций вне этого бюджета.

| Параметр | Значение | Роль |
|---|---|---|
| `InitialCandidates` / `ExpandedCandidates` / `MaxCandidatesPerLabel` | 16 / 48 / 96 | предпочтительный / полный пул первого прохода / **единственный** потолок кандидатов на текст |
| `MaxSearchSteps` | 7 | единый предел рядов и продольных шагов для Recovery/Wide |
| `RecoveryCandidates` / `MaxCandidatesPerLabel` | 72 / 96 | потолок пула recovery-стадии, не выше `MaxCandidatesPerLabel` |
| `SmallGroupSize` | 24 | малая компонента для полного поиска |
| `ComponentBudgetMs` / `ViewBudgetMs` | 30 / 500 | бюджет solver компоненты / общий deadline чистого расчёта вида |
| `NodeLimit` | 100_000 | предел узлов solver |
| `MaxPreparationChecks` | 1_000_000 | предел проверок при фильтре пула и сборке графа |
| матрица совместимости | `count × cap × count` | пары кандидатов; `cap` — фактический max пула компоненты, ≤ `MaxCandidatesPerLabel` (96, не `ulong`/48) |

Остановка подготовки по времени даёт `UnresolvedTimeLimit` / `TimeLimit`, по числу проверок — `UnresolvedResourceLimit` / `CandidateLimit`, с диагностикой по подписям. `ObstacleBlocked` означает исчерпание источника слотов стадии при статическом фильтре, а не отсечение заблокированного префикса cap-ом. Достижение лимита solver даёт `UnresolvedResourceLimit` / `UnresolvedTimeLimit` / `FeasibleTimeLimited`, а не доказанную невозможность. Проверки коллизий не пропускаются.

**Воспроизводимый режим (тесты с достаточным бюджетом):** каноническая сортировка (`Origin.X`, `Origin.Y`, `ChainKey`, `Sequence`, `TextKey`), стабильные ключи, детерминированный solver без случайности. Перестановка входных коллекций сохраняет геометрический результат (`TextKey → CandidateKey`).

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
| Совместность | `PerpendicularCornerIsSolvedTogether`, `GreedyDeadEndStillFindsKnownPoolSolution`, `ChainOrderJoinsTextsWithoutEnvelopeOverlap`, `OverlappingEnvelopesWithoutCandidateConflictStaySeparate`, `CandidateConflictJoinsComponents`, `HorizontalVerticalConflictJoinsComponents` |
| Apply (чистая модель) | `LabelApplyTests` — ключи, отказ середины, путь leader, restore, смешанный ApplyFailure, непроверенный путь выноски не блокирует Success, `PreferencesUnproven`, финальный конфликт компонент |
| Коллизии | `LabelGeometryTests` (касание, OBB, `OrderTolerance`), `LabelGroupSolverTests` (`Conflicts*`, `SegmentHitsBox*`), `PlanHostObstaclePolicyTests` |
| Неразрешимость | пустой/несовместимый пул, `UnresolvedOriginalGeometryBlocksOverlappingNeighbor`, `SolveZeroBudget*`, `SolveNodeLimitBoundsSearchDeterministically` |
| Оптимизация | `SolveMatchesExhaustiveSearchForSmallDeterministicGroups` (500 seeded групп, `Blocks`, независимая полная стоимость, с/без incumbent), `SolveZeroBudgetRetainsValidIncumbentWithoutClaimingOptimality` |
| Apply (чистая модель) | `LabelApplyTests` — ключи, отказ середины, путь leader, restore, смешанный ApplyFailure, непроверенный путь выноски не блокирует Success, `PreferencesUnproven`, финальный конфликт компонент |
| Повторяемость | `InputOrderDoesNotChangeSparsePositions`, `InputOrderDoesNotChangeJointShortGeometry`, `InputOrderDoesNotChangeTextKeyCandidateMap`; геометрический Sequence — `ReversedChainOrdersSegmentsByCanonicalAlong`, `ReversedChainSendsFirstGeometricShortToNegativeAlong` |
| Нагрузка | `ThousandSparseLabelsNeedNoSearch`; `DenseIndependentGroupsStayWithinBudget`; `PathologicalComponentIsBoundedByBudgetAndPairs` |
| Apply / регенерация / native leader на хосте | **не проверено** — см. протокол ниже |

---

## Проверка correctness и performance (2026-09-17)

База: `b092c9f`. `LabelLayoutRegressionTests` воспроизводит потерю chain-order связей при зазоре меньше допуска и обратном Sequence, свободный слот после заблокированных первых 96, локальный контракт Standard/Recovery для стороны и фазы, остановку подготовки/recovery по общему deadline, сохранение независимой компоненты и ленивое создание с кэшем. Grouping дополнительно сравнивается с полным графом `Blocks` на 200 seeded наборах. Контрпример pruning / lower bounds / `NarrowDomains` solver на проверенных малых пулах не найден; solver не изменён.

Для профилирования использован временный Release/net8 console harness, вызывающий реальные `SolveTwentyFourShortsKeepsCanonicalOrder`, `ThousandSparseLabelsNeedNoSearch`, `DenseIndependentGroupsStayWithinBudget` (5 прогревов, затем 100/200/100 повторов), `dotnet-trace` sampled-thread-time. Это синтетические сценарии, не замер Revit-модели. В первом профиле `SelectLabel` — 0.27% inclusive, `CompatibleChoices` — 6.39%, component building — 32.86%; оснований для замены solver на битовую оптимизацию нет. Общий deadline требует дополнительных проверок времени; повторное чтение часов устранено, polling grouping прорежен. В зависимости от прогрева медиана sparse-1000 — около 5–7 мс, dense — 3–6 мс; ускорение относительно HEAD не заявляется.

## Протокол host-проверки

Revit на машине агента при закрытии тикета 08 недоступен. Сборка и unit-тесты не подтверждают Revit API.

Непроверенные обязательные условия (частичная готовность, не завершённая реализация на хосте):

| Сценарий | Что должно наблюдаться | Факт |
|---|---|---|
| Apply компоненты | запись `TextPosition` после `DIM_LEADER = 1` / `HasLeader` на одиночном размере; регенерация; фактическая геометрия в `ApplyToleranceFt` | не выполнялся |
| Откат компоненты | отказ середины / изменённый путь leader → `SubTransaction` RollBack, snapshot восстановлен | не выполнялся |
| Сбой восстановления | охватывающая TX размеров откатывается, пользователь видит отказ, не тихий `Success` | не выполнялся |
| Native leader смешанной цепочки | Long без видимой выноски при общем `DIM_LEADER`; Short с выноской; путь полки | не выполнялся |
| Фактический путь выноски после regen | `TextPosition` и путь полки совпадают с прогнозом в `ApplyToleranceFt` | не выполнялся — API не отдаёт elbow; `LeaderEndPosition` у цепочки не читается; unit-тесты: без обеих точек прогноз полки не считается post-Apply геометрией, `LeaderPathVerified=false`, вид не Partial при совпадении `TextPosition` |
| Locked-выноски окружения | сохраняемые подписи и их выноски в коллизиях | не выполнялся — в окружение входят только proxy-box |
| Подготовка `DIM_LEADER` 0→1 | сохраняемые locked-размеры не сдвигают `TextPosition` непредусмотренно | не выполнялся |

Шаблон записи, когда хост доступен: Revit-версия, типы размеров H/V, масштаб вида, сценарий, фактический результат. Если наблюдается сдвиг сохраняемых текстов или нативный путь полки на цепочке — остановить и описать факт, не обходить догадкой.
