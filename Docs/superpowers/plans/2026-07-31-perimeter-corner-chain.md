# Perimeter Corner Chain Recovery Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Восстанавливать безопасные простые цепочки отклонённых прямых стен между двумя выбранными фасадными стенами.

**Architecture:** После topology confirmation строится endpoint-граф оставшихся прямых `Wall`. Компонента добавляется целиком только как неветвящаяся цепочка с двумя контактами к разным выбранным стенам и ненулевым flood evidence хотя бы у одного участника.

**Tech Stack:** C#; Autodesk Revit API `Wall`, `Line`, `XYZ`; `Debug.R23`.

## Global Constraints

- Только endpoint-to-endpoint, допуск 300 мм.
- Степень каждого endpoint внутри компонента не больше 1; компонент без циклов.
- Ровно два свободных endpoint, оба касаются разных выбранных стен.
- Хотя бы один ElementId компонента входит в `AnyOutside`.
- Grid 300, `500/0.5`, минимум 10 проб не меняются.
- Сборка только `Debug.R23`; реализацию не коммитить.

---

### Task 1: Построить endpoint-граф и подтвердить цепочки

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

**Interfaces:**
- Consumes: `elements`, итоговые `candidates`, `flood.AnyOutside`.
- Produces: `long[] ConfirmCornerChains(...)` и дополненный `candidates`.

- [ ] **Step 1: Добавить модель прямой стены**

Private record хранит `ElementId`, `Start`, `End`; создаётся только для `Wall` с `LocationCurve.Curve is Line`.

- [ ] **Step 2: Построить связи отклонённых стен**

Для каждой пары выбрать ближайшую пару торцов в 2D. Если расстояние ≤ `ContourVertexMergeMm`, добавить одно ребро и увеличить счётчики соответствующих endpoint.

- [ ] **Step 3: Проверить компонент**

Через BFS получить компонент. Принять его, если число рёбер равно `walls - 1`, ни один endpoint не имеет больше одной внутренней связи, свободных endpoint ровно два, они касаются endpoint двух разных выбранных стен, и `AnyOutside` пересекает компонент.

- [ ] **Step 4: Добавить подтверждённые ID**

Добавить стены принятой компоненты в `candidates`, вернуть отсортированные raw ID для лога `cornerChainConfirmed`.

### Task 2: Лог, документация и проверка

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`
- Modify: `Docs/AutoDimension.md`

- [ ] **Step 1: Расширить `Perimeter ids`**

```text
selected=[...], topologyConfirmed=[...], cornerChainConfirmed=[...], topologyMissing=[...]
```

- [ ] **Step 2: Документировать порядок flood → topology → corner chain**

Описать запрет ветвлений, два фасадных контакта и ненулевое evidence.

- [ ] **Step 3: Собрать R23**

```powershell
dotnet restore RevitBIMFusion.sln --property:Configuration=Debug.R23
dotnet build RevitBIMFusion.sln --configuration Debug.R23 --no-restore --verbosity minimal
git diff --check
```

Expected: build exit 0, 0 errors; whitespace errors отсутствуют.

- [ ] **Step 4: Проверить Revit-лог**

Ожидать `5214809`, `5214815`, `5214817` в `selected` и `cornerChainConfirmed`; `5352863` остаётся в `topologyConfirmed`.
