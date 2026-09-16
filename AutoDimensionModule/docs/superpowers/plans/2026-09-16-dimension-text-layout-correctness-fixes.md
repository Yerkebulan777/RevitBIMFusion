# Dimension Text Layout Correctness Fixes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Довести текущую кандидатную раскладку размерного текста до контракта `2026-09-16-dimension-text-layout-agent-instructions.md`, не переписывая уже работающую архитектуру совместного поиска.

**Architecture:** Сохранить текущий pipeline `snapshot → normalized proxy → candidates → conflict components → bounded solver → atomic Apply`. Исправления локальны: канонический порядок сегментов, генерация TerminalShort Phase B и шагов рядов, две ошибки целевой функции, безопасная работа больших компонент и честная проверка фактической Revit-геометрии выносок.

**Tech Stack:** C#, Revit API, `AutoDimensionModule.Tests` (`net8.0` pure-logic tests), текущий `LabelGroupSolver` bounded search. OR-Tools/Z3 не подключать в рамках этого плана.

**Spec:** `AutoDimensionModule/docs/superpowers/specs/2026-09-16-dimension-text-layout-agent-instructions.md`

**Audited HEAD:** `2269f0cb15194ec31367f9970faf4e7c16eb3a2d`

## Global Constraints

- Фактическую строку текста не измерять: proxy-width остаётся на эталоне `3.5` символа.
- Свободный Long остаётся штатным и закреплённым.
- TerminalShort: Phase A = пять наружных продольных шагов; Phase B сохраняет наружное продольное направление.
- Геометрия, порядок, закреплённые Long и совместимость leader — жёсткие ограничения.
- Greedy — только baseline/seed; финальный выбор конфликтующей компоненты делает совместный поиск.
- Не объявлять тайм-аут доказательством невозможности.
- Не добавлять production-зависимость OR-Tools/Z3 без отдельного Revit deployment spike.
- Не менять алгоритмы периметра, комнат, выбора граней и создания размеров, кроме необходимой нормализации порядка layout-сегментов.

---

## Task 1: Канонизировать порядок сегментов цепочки

**Why:** Сейчас `DimensionTextPositions.TryReadLayoutSegments` сохраняет порядок `dimension.Segments`, а `DimensionTextLayoutSession.Place` канонизирует `Along`. `LabelClassifier` затем трактует `Sequence=0` как начало `−U`. Если исходная линия направлена противоположно канонической оси, крайние Short могут получить направление ухода внутрь группы. Контракт требует геометрического порядка после канонической сортировки.

**Files:**
- Modify: `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`
- Optionally modify if cleaner: `AutoDimensionModule/Services/DimensionTextPositions.cs`
- Test: `AutoDimensionModule.Tests/LabelClassifierTests.cs`
- Test: добавить чистый helper-test для нормализации порядка; если helper вынесен в `Services/TextLayout/LabelChainOrder.cs`, имя должно попадать под существующий `Label*.cs` wildcard тестового проекта.

**Interfaces:**
- Consumes: `layoutSegments`, `handles`, канонический `along`.
- Produces: геометрически отсортированные пары `(TextLayoutSegment, DimensionSegment?)`, где `Sequence` возрастает по `Center·canonicalAlong`.

- [ ] **Step 1: Написать failing test для обратного входного порядка**

Построить 3 Short с центрами `x = 20, 10, 0`, передать канонический `Along=(1,0)` и проверить, что после нормализации последовательность становится `0,10,20`, а классификация даёт левому TerminalShort `Negative`, правому `Positive`.

- [ ] **Step 2: Добавить тест вертикальной обратной цепочки**

Для `Along=(0,1)` вход `y = 30,20,10` должен нормализоваться в `10,20,30` и дать зеркально правильные terminal-направления.

- [ ] **Step 3: Реализовать сортировку пар сегмент+handle**

Сортировать по `segment.Center.DotProduct(canonicalAlong)`, затем стабильным геометрическим tie-break `X/Y`, не по `ElementId` и не по порядку обхода. Handle обязан перемещаться вместе со своим сегментом.

- [ ] **Step 4: Назначать `Sequence` только после сортировки**

`LayoutLabel.Sequence` должен быть каноническим геометрическим индексом. `TextKey = ChainKey + ':' + Sequence` после этого становится стабильным относительно направления исходной Revit-линии.

- [ ] **Step 5: Выполнить связанные тесты**

Run:
```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "LabelClassifierTests|LabelChainKeysTests|LabelTerminalShortTests"
```
Expected: PASS.

---

## Task 2: Исправить TerminalShort Phase B и централизовать шаг рядов

**Why:** `LabelCandidates.AddAlongPhase` в Phase B сейчас начинает с `k=0`, поэтому создаёт поперечный кандидат без наружного продольного ухода. Это противоречит правилу: после пяти неудачных Phase A крайний текст идёт поперёк, но продолжает смещаться наружу. Дополнительно ряд задаётся магическим `label.Height * 1.8`, а `RowGapSheetMm` из конфигурации не используется.

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelLayoutConfig.cs`
- Modify: `AutoDimensionModule/Services/TextLayout/LabelCandidates.cs`
- Test: `AutoDimensionModule.Tests/LabelTerminalShortTests.cs`
- Test: `AutoDimensionModule.Tests/LabelLayoutMetricsTests.cs`

**Interfaces:**
- Add/produce: `RowPitch(proxyHeight, rowGap)` либо эквивалентный централизованный helper.
- Phase B TerminalShort: только `k >= 1` в разрешённом наружном направлении, кроме явно двухстороннего одиночного Short.

- [ ] **Step 1: Написать failing test `PhaseBPreservesOutwardAlongShift`**

Для начала короткой группы все Phase B candidates должны иметь `AlongShift < 0`; для конца — `AlongShift > 0`. Ни одного `AlongShift == 0`.

- [ ] **Step 2: Написать failing test для пяти заблокированных Phase A**

Заблокировать `k=1..5` на staff-row и проверить, что выбранный Phase B имеет `Row >= 1` **и** ненулевой наружный `AlongShift`.

- [ ] **Step 3: Удалить `k=0` из TerminalShort Phase B**

Для TerminalShort начинать Phase B с `k=1`. Не генерировать внутреннее направление. Для `AlongEscape.Both` разрешить оба наружных варианта как отдельный случай одиночного Short.

- [ ] **Step 4: Заменить `height * 1.8` на конфигурируемый row pitch**

Рекомендуемая модель:
```text
rowPitch = proxyHeight + SheetMmToModelFt(RowGapSheetMm, viewScale)
perpendicularShift = side * row * rowPitch
```
Если `LayoutLabel` не хранит `viewScale`, передать уже рассчитанный `RowGap`/`RowPitch` в snapshot-модель; не выполнять unit conversion внутри solver.

- [ ] **Step 5: Централизовать продольный небольшой шаг InnerShort/Long**

Убрать `label.Width + label.Height * 0.4` как необъяснимую локальную константу. Ввести именованный helper/параметр с единицами. Сохранить текущий визуальный порядок кандидатов, если тесты не требуют другой калибровки.

- [ ] **Step 6: Проверить preferred и reserve rows**

Phase B должен иметь достаточный конечный набор рядов. Если `PreferredRows` исчерпаны, разрешить reserve rows в полном пуле, но solver должен предпочитать ближайшие по objective.

- [ ] **Step 7: Выполнить тесты кандидатов/метрик**

Run:
```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "LabelTerminalShortTests|LabelLayoutMetricsTests|LabelBatchLayoutTests"
```
Expected: PASS.

---

## Task 3: Исправить две ошибки лексикографической стоимости

**Why:** Production `LabelGroupSolver` в целом соответствует новому вектору целей, но `StepA` учитывает номер продольного шага только в Phase A, а `OccupiedRows` считает `Row=1` на preferred и opposite side одним и тем же физическим рядом.

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelGroupSolver.cs`
- Test: `AutoDimensionModule.Tests/LabelGroupSolverTests.cs`

- [ ] **Step 1: Написать failing test для Phase B step**

Дать TerminalShort два одинаково допустимых Phase B кандидата на одной стороне/ряду с `Step=1` и `Step=4`, выровняв остальные старшие критерии. Solver обязан выбрать `Step=1`.

- [ ] **Step 2: Считать terminal step в обеих фазах**

Заменить смысл `StepA` на `TerminalStepCost`:
```csharp
int terminalStep = candidate.Kind == LabelKind.TerminalShort ? candidate.Step : 0;
```
Порядок цели оставить после `MaxOffset` и до `LeaderLength`.

- [ ] **Step 3: Написать failing test для рядов на разных сторонах**

Комбинация `(Side=+1, Row=1)` + `(Side=-1, Row=1)` должна занимать два физических ряда, а не один.

- [ ] **Step 4: Исправить `OccupiedRows`**

Уникальность ряда считать минимум по `(Side, Row)` внутри одной непрерывной Short-группы. Long должен разделять группы. Не объединять два разных short-runs одной цепочки только потому, что у них одинаковый номер ряда.

- [ ] **Step 5: Не менять доказательство preferred-side/Phase-A без необходимости**

Сохранить новый механизм `ProvePreferences` из HEAD `2269f0cb...`. Добавленные тесты timeout/unproven должны остаться зелёными.

- [ ] **Step 6: Повторить exhaustive oracle test**

Обновить тестовый независимый `Cost(...)` так, чтобы он отражал новый контракт, а не копировал ошибку production-кода. Проверить 30+ детерминированных малых наборов полным перебором.

Run:
```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "LabelGroupSolverTests"
```
Expected: PASS.

---

## Task 4: Сделать большие компоненты безопасными при отсутствии global seed

**Why:** `ImproveLarge` сейчас допускает `initial == null` и начинает с `choices = -1`. Контракт разрешает локальное улучшение большой компоненты только после получения допустимого решения всей компоненты. Локально допустимые окна не являются доказательством глобальной допустимости.

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`
- Test: `AutoDimensionModule.Tests/LabelBatchLayoutTests.cs`

- [ ] **Step 1: Добавить тест большой компоненты без greedy seed**

Создать `SmallGroupSize + 1` подписей, где обычный greedy не находит решение, но допустимая глобальная комбинация существует. Проверить: код либо находит полный feasible seed bounded-search/repair-проходом, либо возвращает честный `UnresolvedTimeLimit/ResourceLimit`; он не должен собирать частичный результат из независимых окон и называть его `Feasible`.

- [ ] **Step 2: Добавить тест boundary-conflict между двумя локальными окнами**

Оба окна по отдельности имеют решения, но выбранные независимо boundary-кандидаты конфликтуют. Финальный результат не должен содержать конфликт.

- [ ] **Step 3: Перед `ImproveLarge` гарантировать full-component feasibility**

Если `initial == null`, выполнить ограниченный поиск/repair специально для получения **одного полного feasible решения**. Он может быть эвристическим и time-bounded, но должен проверять всю компоненту.

- [ ] **Step 4: Если full seed не найден, не запускать local optimization**

Вернуть статус по фактической причине:
- бюджет времени закончился → `UnresolvedTimeLimit`;
- node/preparation limit → `UnresolvedResourceLimit`;
- только исчерпывающий доказанный поиск полного ограниченного пула → `UnresolvedCandidateSet`.

- [ ] **Step 5: Локальные окна всегда фиксируют внешнее окружение**

`LocalOptions` должен отбрасывать кандидаты, конфликтующие с выбранными кандидатами всех элементов вне текущего окна. После каждого принятого окна проверять полную компоненту `LabelGeometry.Blocks`.

- [ ] **Step 6: Результат не должен ухудшать global baseline**

Хранить лучший полный feasible vector. При локальном проходе принимать новое состояние только если оно допустимо целиком и лексикографически не хуже текущего полного состояния.

Run:
```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "LabelBatchLayoutTests|LabelGroupSolverTests"
```
Expected: PASS.

---

## Task 5: Убрать зависимость детерминизма от transient `Id`

**Why:** `LabelBatchLayout.Compare` использует `LayoutLabel.Id` как последний tie-break. `Id` формируется из `_pending.Count` и зависит от порядка создания цепочек. При полном поиске это обычно не меняет оптимум, но при ограниченном времени может изменить обход и feasible-result. Контракт требует стабильного результата относительно порядка обхода.

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`
- Modify if needed: `AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs`
- Test: `AutoDimensionModule.Tests/LabelBatchLayoutTests.cs`

- [ ] **Step 1: Добавить reverse-input test**

Запустить один и тот же геометрический snapshot в прямом и обратном порядке входного массива, сохранив стабильные `ChainKey/Sequence`; сравнить выбранные `TextKey → CandidateKey`.

- [ ] **Step 2: Сортировать по стабильному ключу**

После геометрических координат tie-break должен использовать `ChainKey`, `Sequence`/`TextKey`, а не `_pending.Count`.

- [ ] **Step 3: Для независимого одного текста выбирать минимум по той же Cost semantics**

Не полагаться на «первый candidate в списке» как на неявный objective. Использовать общий comparator/rank либо явно документированный deterministic candidate order с отдельным тестом.

Run:
```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "LabelBatchLayoutTests"
```
Expected: PASS.

---

## Task 6: Отделить проверенную Revit-геометрию leader от прогнозной

**Why:** Solver строит `Origin → Elbow → End`, но после записи `ObserveActual` помечает `LeaderPathVerified=false` и фактический путь не читает. При этом `LabelGeometry.Conflicts` всё ещё может использовать сохранённые прогнозные `Elbow/End`. Финальный статус честно становится Partial, однако такой путь нельзя считать подтверждённой post-Apply геометрией.

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelApply.cs`
- Modify: `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`
- Test: `AutoDimensionModule.Tests/LabelApplyTests.cs`
- Host/manual verification: Revit 2023 минимум; затем поддерживаемые версии по матрице проекта.

- [ ] **Step 1: Добавить pure-logic test `UnverifiedLeaderIsNotValidatedAsActualPath`**

После `ObserveActual` для moved candidate проверить, что код не использует старые `Elbow/End` как доказанную фактическую выноску.

- [ ] **Step 2: Провести Revit host spike для leader geometry**

На одиночном и chain dimension проверить:
- scope `DIM_LEADER`/`HasLeader`;
- фактическую форму после продольного переноса;
- фактическую форму после поперечного переноса;
- есть ли API-способ прочитать elbow/end либо однозначно вывести их из documented behavior.

- [ ] **Step 3A: Если путь можно подтвердить — читать и валидировать его**

`TryReadActual` должен вернуть реальный leader path и `LeaderPathVerified=true`. Тогда post-Apply `LabelGeometry` может использовать его для окончательной гарантии.

- [ ] **Step 3B: Если путь нельзя подтвердить — не притворяться, что прогноз = факт**

В `ObserveActual` не переносить/не сохранять прогнозный путь как actual evidence. Финальная проверка может подтвердить только text proxy и позиции; статус компоненты остаётся Partial/unsupported leader geometry. Лог должен явно называть это ограничение.

- [ ] **Step 4: То же правило применить к static kept dimensions**

`ExistingLinearDimensionPolicy` сейчас корректно не выдумывает elbow, но это означает, что пересечение нового leader со старым leader не гарантируется. Оставить как явное ограничение либо получить реальную геометрию тем же host-подтверждённым способом.

- [ ] **Step 5: Добавить host acceptance cases**

Проверить минимум: leader-text, leader-leader, H/V угол, Terminal Phase A и B, rollback компоненты при отклонённой позиции.

---

## Task 7: Полная регрессия и документация фактических гарантий

**Files:**
- Modify after code is final: `Docs/AutoDimension-TextLayout.md`
- Modify if behavior contract changed: `AutoDimensionModule/AGENTS.md`
- Keep spec: `AutoDimensionModule/docs/superpowers/specs/2026-09-16-dimension-text-layout-agent-instructions.md`

- [ ] **Step 1: Выполнить pure-logic suite**

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj
```
Expected: PASS.

- [ ] **Step 2: Выполнить поддерживаемые compile checks без запуска Revit**

```powershell
dotnet build RevitBIMFusion.sln -c Debug.R19 -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false
dotnet build RevitBIMFusion.sln -c Debug.R23 -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false
dotnet build RevitBIMFusion.sln -c Debug.R26 -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false
git diff --check
```
Expected: все команды завершаются успешно.

- [ ] **Step 3: Выполнить host-проверки раскладки**

Минимум сценарии: 2/5/12/24 Short, reversed chain direction, Long–Short–Short–Long, H/V corner, blocked Phase A → Phase B, impossible component, corrected TextPosition after write.

- [ ] **Step 4: Сверить acceptance criteria со spec**

По каждому пункту записать `PASS`, `PARTIAL` или `UNSUPPORTED`. Не повышать `PARTIAL` до `PASS`, если фактический leader path не подтверждён.

- [ ] **Step 5: Обновить документацию только по фактическому поведению**

Не писать, что «leader collisions гарантированы», пока host-проверка действительно не подтверждает модель. Отдельно зафиксировать используемый proxy `3.5 chars`, row/terminal gaps, budgets и solver limits.

---

## Definition of Done

Работа завершена, когда одновременно выполняется следующее:

- направление TerminalShort не зависит от знака исходной Revit-линии;
- Phase B всегда сохраняет наружный longitudinal escape;
- row spacing использует централизованные sheet-unit параметры;
- solver оптимизирует terminal step в обеих фазах и различает ряды на разных сторонах;
- большая компонента никогда не объявляется feasible из набора локально совместимых, но глобально несовместимых окон;
- time-limited результат детерминирован по стабильным ключам, а не по `_pending.Count`;
- post-Apply проверка не выдаёт прогнозный leader path за фактический;
- все pure tests и build checks проходят;
- Revit-host ограничения явно подтверждены или явно помечены Partial/Unsupported.
