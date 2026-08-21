# Настройка финального фильтра границ помещений: план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сохранить shared-линии длиннее 5000 мм и ограничить nested-отсев зазором 1000 мм.

**Architecture:** Добавить чистый `RoomBoundaryCullPolicy` с двумя граничными решениями и вызвать его из `RoomBoundaryFilter.Apply`. Перед каждым `continue` финального фильтра записывать структурированную DBG-строку с причиной и идентификаторами линии.

**Tech Stack:** C#, xUnit, Revit API, Microsoft.Extensions.Logging.

**Spec:** `Docs/superpowers/specs/2026-08-21-room-boundary-filter-design.md`

## Global Constraints

- Совместимость с `net47`, `net48` и `net8.0-windows`.
- Тесты — `AutoDimensionModule.Tests` под `net8.0`.
- Не менять CrossMerge, Hole-пары и отсев стадии 05.

---

### Task 1: Зафиксировать правила отсева тестами

**Files:**
- Create: `AutoDimensionModule.Tests/RoomBoundaryCullPolicyTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`
- Create: `AutoDimensionModule/Services/RoomBoundaryCullPolicy.cs`
- Modify: `AutoDimensionModule/Core/DimensionThresholds.cs`

**Interfaces:**
- Consumes: `DimensionThresholds`.
- Produces: `RoomBoundaryCullPolicy.ShouldCullSharedDuplicate(double)` и `RoomBoundaryCullPolicy.IsNestedOffsetGapAllowed(double)`.

- [ ] **Step 1: Написать падающие тесты**

```csharp
[Theory]
[InlineData(5000, true)]
[InlineData(5001, false)]
public void SharedDuplicateCullStopsAboveFiveMeters(double lengthMm, bool expected) =>
    Assert.Equal(expected, RoomBoundaryCullPolicy.ShouldCullSharedDuplicate(lengthMm));

[Theory]
[InlineData(1000, true)]
[InlineData(1001, false)]
public void NestedOffsetGapStopsAboveOneMeter(double gapMm, bool expected) =>
    Assert.Equal(expected, RoomBoundaryCullPolicy.IsNestedOffsetGapAllowed(gapMm));
```

- [ ] **Step 2: Запустить тест и убедиться в RED**

Run: `dotnet test AutoDimensionModule.Tests --filter "FullyQualifiedName~RoomBoundaryCullPolicyTests"`

Expected: FAIL, так как policy ещё не существует.

- [ ] **Step 3: Внести минимальную правку порогов**

```csharp
internal static class RoomBoundaryCullPolicy
{
    public static bool ShouldCullSharedDuplicate(double lengthMm) =>
        lengthMm <= DimensionThresholds.SharedBoundaryKeepLengthMm;

    public static bool IsNestedOffsetGapAllowed(double gapMm) =>
        gapMm <= DimensionThresholds.NestedOppositeMaxGapMm;
}
```

- [ ] **Step 4: Запустить тест и убедиться в GREEN**

Run: `dotnet test AutoDimensionModule.Tests --filter "FullyQualifiedName~RoomBoundaryCullPolicyTests"`

Expected: PASS.

### Task 2: Применить порог и логировать отсев

**Files:**
- Modify: `AutoDimensionModule/Services/RoomBoundaryFilter.cs:27-57, 175-201`
- Modify: `Docs/AutoDimension-Rooms.md:374-400`

**Interfaces:**
- Consumes: `RoomBoundaryCullPolicy`, `DimLog.Logger`.
- Produces: финальная стадия сохраняет shared-линию длиннее 5000 мм и пишет DBG-причину каждого удаления.

- [ ] **Step 1: Ввести условие shared-дубликата**

```csharp
if (RoomBoundaryCullPolicy.ShouldCullSharedDuplicate(lineLengthMm)
    && HasLosingOppositeSide(byBoundaryElement, line))
```

- [ ] **Step 2: Добавить краткие структурированные DBG-записи**

```csharp
log.Logger?.LogDebug("room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}", reason, lineLengthMm, rooms, ids);
```

- [ ] **Step 3: Обновить документацию**

Указать 5000 мм как защиту shared-линий и 1000 мм как предел nested.

- [ ] **Step 4: Запустить весь тестовый проект**

Run: `dotnet test AutoDimensionModule.Tests`

Expected: PASS.

### Task 3: Проверить интеграцию модуля

**Files:**
- Verify: `AutoDimensionModule/AutoDimensionModule.csproj`

- [ ] **Step 1: Собрать рабочую конфигурацию**

Run: `dotnet build -c Debug.R23`

Expected: PASS без ошибок.

- [ ] **Step 2: Проверить изменённые символы GitNexus**

Run: `detect_changes({ scope: "all", repo: "RevitBIMFusion" })`

Expected: затронуты только финальный фильтр, пороги, тесты и документация.
