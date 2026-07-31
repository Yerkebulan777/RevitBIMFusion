# Perimeter Topology Confirmation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Восстанавливать flood-отклонённые наружные стены, подтверждённые крупнейшим topology-контуром и хотя бы одной наружной пробой.

**Architecture:** Flood остаётся основным фильтром. `CollectFloodCandidates` дополнительно отдаёт стены с ненулевым наружным свидетельством; после topology эти ID пересекаются с `ExteriorCycle` и объединяются с основными кандидатами.

**Tech Stack:** C#; Autodesk Revit API; GeometryUtils topology; `Debug.R23` / net48.

## Global Constraints

- Сетка 300 мм, пороги `500/0.5` и минимум 10 проб не меняются.
- Topology без flood-свидетельства не может добавить стену.
- Debug и production должны использовать одинаковый итоговый набор периметра.
- Evidence-лог сохраняется.
- Собирать для проверки только `Debug.R23`.
- Коммит реализации не выполнять из-за существующих пользовательских изменений.

---

### Task 1: Вернуть ненулевое flood-свидетельство

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

**Interfaces:**
- Produces: private `FloodClassificationResult` с `Candidates` и `AnyOutside`.

- [ ] **Step 1: Добавить результат классификации**

```csharp
private sealed record FloodClassificationResult(
    HashSet<ElementId> Candidates,
    HashSet<ElementId> AnyOutside);
```

- [ ] **Step 2: Изменить `CollectFloodCandidates`**

Метод возвращает `FloodClassificationResult`. Для каждой не-колонны после агрегации добавить ID в `AnyOutside`, если:

```csharp
Math.Max(pair.Value.Plus, pair.Value.Minus) > 0
```

Основная проверка `IsExposedEnough` остаётся без изменений.

### Task 2: Применить topology confirmation

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`
- Modify: `Docs/AutoDimension.md`

**Interfaces:**
- Consumes: `FloodClassificationResult.AnyOutside`, `TopologyBuildResult.ExteriorCycle`.
- Produces: итоговый `PerimeterFindResult.Elements` после объединения.

- [ ] **Step 1: Всегда строить topology для периметрального прохода**

В координаторе передавать:

```csharp
_options.CreatePerimeterDimensions
```

вместо зависимости от `UseDebugLines`.

- [ ] **Step 2: Пересечь topology и flood evidence**

После `BuildTopology` собрать raw ID внешнего цикла и добавить в кандидаты только ID из `AnyOutside`, присутствующие в цикле. Вычислять `perimeter` после объединения.

- [ ] **Step 3: Обновить лог**

Формат:

```text
Perimeter ids: selected=[...], topologyConfirmed=[...], topologyMissing=[...]
```

`topologyMissing` вычислять после confirmation.

- [ ] **Step 4: Обновить документацию**

Описать правило `ExteriorCycle AND outside > 0` и одинаковое применение в debug/production.

### Task 3: Проверка

**Files:**
- Verify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`
- Verify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`

- [ ] **Step 1: Проверить формат и diff**

```powershell
git diff --check
```

- [ ] **Step 2: Собрать R23**

```powershell
dotnet restore RevitBIMFusion.sln --property:Configuration=Debug.R23
dotnet build RevitBIMFusion.sln --configuration Debug.R23 --no-restore --verbosity minimal
```

Expected: exit code 0, 0 errors.

- [ ] **Step 3: Проверить модель**

В `TEST_AR2_M3 DIM.log` ожидать `5352863` одновременно в `selected` и `topologyConfirmed`, но не в `topologyMissing`.
