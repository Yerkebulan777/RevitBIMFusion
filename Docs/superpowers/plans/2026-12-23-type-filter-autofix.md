# Type Filter for Auto-Fix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let family type names of clash elements restrict which clashes auto-fix touches.

**Architecture:** Type rules (Skip / Manual lists) live beside the prefix rules in `ClashWallGroupSettings`. The existing wall scan also reads type names of both elements of every clash, from the active model and links. The view model combines prefix group and type rules into the same `WallGroup` / `SecondWallGroup` that the list, filters and `ClashAutoFix.BuildPlan` already use.

**Tech Stack:** C#, WPF, Revit API, xUnit (net8.0).

**Spec:** `Docs/superpowers/specs/2026-12-23-type-filter-autofix-design.md`

## Global Constraints

- Type name format: `Семейство : Тип`. Comparison: `StringComparer.OrdinalIgnoreCase`.
- Strictness: «Пропустить» > «Вручную» > «Авто». A type rule never turns a clash into «Авто».
- With at least one type rule, a clash with an unreadable element type goes to «Вручную».
- No rules in `Types` → behaviour is exactly as before.
- UI label of «no rule» for a type: «Как у стены».
- Tests stay Revit-free (`ClashWorksModule.Tests.csproj` links Core and view models).
- Test command: `dotnet test ClashWorksModule.Tests/ClashWorksModule.Tests.csproj -c Debug.R23`.

## Review Focus

- Settings XML without `Types`, or with a broken one: loads, prefix rules intact.
- Changing a prefix group after type rules exist: type rules survive (Task 1).
- Link unloaded or element deleted, with a Skip rule present: clash is «Вручную», never cut (Task 1, 2).
- Duct + insulation merged row where only the hidden row's type is Skip: the visible row is skipped (Task 2).
- Element with no type at all (`GetTypeId` invalid): empty name, not treated as unreadable (Task 2).

---

### Task 1: Type rules in settings

**Files:**

- Modify: `ClashWorksModule/Core/ClashWallGroups.cs`
- Test: `ClashWorksModule.Tests/ClashWallGroupsTests.cs`

**Interfaces — Produces** (members of `ClashWallGroupSettings`):

- `IReadOnlyList<string> SkipTypes`, `IReadOnlyList<string> ManualTypes`, `bool HasTypeRules`
- `ClashWallGroup TypeGroup(string typeName)` → `Skip`, `Manual` or `None`
- `ClashWallGroupSettings WithTypeGroup(string typeName, ClashWallGroup group)`; `None` removes the rule, `Cut` counts as `None`
- `ClashWallGroup ApplyTypes(ClashWallGroup prefixGroup, IReadOnlyList<string?> typeNames)`; `null` entry = unreadable type, `""` = element has no type
- `record ClashGroupFact(ClashHostKind Kind, string Prefix, string? SecondPrefix, string?[] Types)`
- `ClashWallGroup Classify(ClashGroupFact fact)` → `ApplyTypes` on each wall, then `ClashWallJoinRules.PairGroup` for a pair

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("Cut", new[] { "Трубы : ВГП" }, "Skip")]
[InlineData("Cut", new[] { "лоток : 400" }, "Manual")]
[InlineData("Cut", new[] { "Лоток : 400", "Трубы : ВГП" }, "Skip")]
[InlineData("Manual", new[] { "Прочее : A" }, "Manual")]
[InlineData("Cut", new[] { "Прочее : A", "" }, "Cut")]
[InlineData("Cut", new string?[] { null }, "Manual")]
[InlineData("Skip", new string?[] { null }, "Skip")]
[InlineData("None", new[] { "Трубы : ВГП" }, "None")]
public void TypeRulesOnlyMakeAGroupStricter(string prefix, string?[] types, string expected)
{
    var settings = new ClashWallGroupSettings()
        .WithTypeGroup("Трубы : ВГП", ClashWallGroup.Skip)
        .WithTypeGroup("Лоток : 400", ClashWallGroup.Manual);
    Assert.Equal(Enum.Parse<ClashWallGroup>(expected),
        settings.ApplyTypes(Enum.Parse<ClashWallGroup>(prefix), types));
}

[Fact]
public void WithoutTypeRulesUnreadableTypeKeepsThePrefixGroup() =>
    Assert.Equal(ClashWallGroup.Cut, new ClashWallGroupSettings().ApplyTypes(ClashWallGroup.Cut, [null]));

[Fact]
public void TypeRulesSurvivePrefixEditsAndReload()
{
    using var temp = new TempDirectory();
    string path = Path.Combine(temp.Create(), "ClashWallGroups.xml");
    new ClashWallGroupSettings()
        .WithTypeGroup("Трубы : ВГП", ClashWallGroup.Skip)
        .WithPrefixGroup(ClashHostKind.Wall, "ПМ", ClashWallGroup.Cut)
        .Save(path);
    var loaded = ClashWallGroupSettings.Load(path);
    Assert.Equal(["Трубы : ВГП"], loaded.SkipTypes);
    Assert.Equal(ClashWallGroup.Cut, loaded.ClassifyPrefix(ClashHostKind.Wall, "ПМ"));
    Assert.False(loaded.WithTypeGroup("трубы : вгп", ClashWallGroup.None).HasTypeRules);
}
```

- [ ] **Step 2: Run tests, expect compile failure** (`WithTypeGroup` missing)
- [ ] **Step 3: Implement.** XML: `<Types><Skip><Type>…</Type></Skip><Manual>…</Manual></Types>`, written only through the existing temp-file `Save`. `WithPrefixGroup` must pass the type lists on. `ApplyTypes` body is the human contribution point in a learning session.
- [ ] **Step 4: Run tests, expect PASS**
- [ ] **Step 5: Commit** `feat(clashworks): add type rules to wall group settings`

### Task 2: Read types and apply them to clashes

**Files:**

- Create: `ClashWorksModule/Revit/ClashLinkedElements.cs`
- Modify: `ClashWorksModule/Revit/ClashListPlacementHandler.cs`, `ClashWorksModule/Revit/ClashWallScanner.cs`, `ClashWorksModule/Core/ClashWallGroups.cs`, `ClashWorksModule/Core/ClashIssue.cs`, `ClashWorksModule/Ui/ClashReviewViewModel.cs`
- Test: `ClashWorksModule.Tests/ClashReviewViewModelTests.cs`

**Interfaces — Consumes:** Task 1. **Produces:**

- `ClashLinkedElements.Load(Document)` and `.Find(ClashElement) -> Element?`: `LinkedModel` and `FindInLinkedModels` moved out of `ClashListPlacementHandler` unchanged.
- `ClashWallScanSnapshot.TypeByElement : IReadOnlyDictionary<ClashElement, string>` (init, default empty). Missing key = unreadable.
- `ClashIssue.TypeNames : string?[]` (both elements of the row and of every `Inner` row), `ClashIssue.TypeRuleNote : string?`
- `ClashReviewViewModel.CurrentGroupFacts : IReadOnlyList<ClashGroupFact>?` (non-inner clashes with a host)
- `ClashIssue.EffectiveGroup : ClashWallGroup` — `PairGroup(WallGroup, SecondWallGroup)` for a wall pair, else `WallGroup`. The list filter, row label, tooltip, summary and `ClashAutoFix.BuildPlan` all read it, so a pair shows the same group everywhere.

- [ ] **Step 1: Write the failing tests** in the style of the existing `ApplyWallScan` tests in that file:
  - `TypeRuleSkipsAClashWhosePrefixIsAuto`: Skip rule on the linked element's type → `WallGroup == Skip`, `WallGroupToolTip` contains the type name, `WallGroupsSummaryText == "Авто: 0 · Пропустить: 1 · Вручную: 0"`.
  - `HiddenInsulationRowTypeSkipsTheVisibleRow`: rule only matches the `Inner` row's element → visible row `Skip`.
  - `UnreadableTypeWithRulesGoesToManual`: snapshot without the linked element → `Manual`.
  - `SavingRulesRegroupsLoadedClashes`: `ApplyWallGroupSettings` removes the rule → back to `Cut`.
  - `WallPairShowsItsPairGroupEverywhere`: first wall «Авто», second «Пропустить» → `EffectiveGroup == Skip`, `WallGroupLabel == "Пропустить"`, the «Авто» filter hides the row, the summary counts it under «Пропустить».
  - `LinksLoadedAfterTheScanRequestANewScan`: replacing link answer → one more `TryRaiseWallScan` on the fake host.
- [ ] **Step 2: Run, expect FAIL**
- [ ] **Step 3: Implement.**
  - Scanner: for each distinct element of `scope.Tests`, take it from the active model (`MatchesProject`) or `ClashLinkedElements.Find`. Name: the element if it is an `ElementType`, else its `GetTypeId()` element, as `$"{type.FamilyName} : {type.Name}"`; no type id → `""`.
  - View model: one private method sets `WallGroup` and `SecondWallGroup` via `ApplyTypes`; use it in `ApplyWallScan` and `ApplyWallGroupSettings`. `UpdateWallGroupSummary` counts `Classify` over `CurrentGroupFacts` instead of `CountGroups(ClashCounts)`.
  - After a replacing link answer set a pending flag; `UpdateProgress` calls `RequestWallScan` when the queue is free.
- [ ] **Step 4: Run all tests, expect PASS**
- [ ] **Step 5: Commit** `feat(clashworks): apply type rules to clash groups`

### Task 3: Recheck types before the model changes

**Files:**

- Modify: `ClashWorksModule/Revit/ClashOpeningTask.cs` (`ExecuteAutoFix`), `ClashWorksModule/Revit/ClashWallJoinTask.cs`

**Interfaces — Consumes:** `ApplyTypes`, the type-name reader from Task 2 (`internal static string ClashWallScanHandler.ReadTypeName(Element)`).

- [ ] **Step 1:** In both places pass the prefix group through `ApplyTypes` with the type names of both elements **and of the elements of every hidden `Inner` row** (insulation, lining) before the existing `Cut` / `CanJoin` check. The auto-fix step resolves the `Inner` elements with `ClashLinkedElements` and passes their names to `ExecuteAutoFix` as `IReadOnlyList<string?> innerTypeNames`; an unreadable one is `null`. Skip message: «Тип элемента или марка конструкции больше не позволяют автоматическое исправление.»
- [ ] **Step 2:** `dotnet build ClashWorksModule/ClashWorksModule.csproj -c Debug.R23`, expect 0 errors (no unit test: Revit API only).
- [ ] **Step 3: Commit** `feat(clashworks): recheck type rules before auto-fix`

### Task 4: «Типы» table and docs

**Files:**

- Modify: `ClashWorksModule/Ui/ClashWallGroupsViewModel.cs`, `ClashWorksModule/Ui/ClashWallGroupsWindow.xaml`, `ClashWorksModule/Ui/ClashReviewWindow.xaml.cs`, `ClashWorksModule/Ui/ClashReviewViewModel.cs`, `Docs/ClashWorks.md`, `ClashWorksModule/AGENTS.md`, `CHANGELOG.md`
- Test: `ClashWorksModule.Tests/ClashWallGroupsTests.cs`

**Interfaces — Consumes:** `ClashGroupFact`, `Classify`, `WithTypeGroup`, `CurrentGroupFacts`. **Produces:** `ClashWallGroupsViewModel.TypeRows : IReadOnlyList<ClashTypeRow>`; `ClashTypeRow(TypeName, ClashCountText, Group, SetWallCommand, SetSkipCommand, SetManualCommand)`; the view model constructor and `UpdateFromScan` gain an optional `IReadOnlyList<ClashGroupFact>? facts`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void TypeRowsCountClashesAndKeepSavedRules()
{
    var settings = new ClashWallGroupSettings().WithTypeGroup("Старый : A", ClashWallGroup.Skip);
    var counts = new Dictionary<(ClashHostKind, string), int> { [(ClashHostKind.Wall, "ПМ")] = 2 };
    ClashGroupFact[] facts =
    [
        new(ClashHostKind.Wall, "ПМ", null, ["Трубы : ВГП", "Базовая стена : 200"]),
        new(ClashHostKind.Wall, "ПМ", null, ["Трубы : ВГП", "Трубы : ВГП", ""]),
    ];
    var vm = new ClashWallGroupsViewModel(settings, null, counts, () => { }, _ => { }, () => { }, facts);

    Assert.Equal(["Трубы : ВГП", "Базовая стена : 200", "Старый : A"], vm.TypeRows.Select(row => row.TypeName));
    Assert.Equal(["2", "1", "0"], vm.TypeRows.Select(row => row.ClashCountText));
    vm.Rows[0].SetCutCommand.Execute(null);
    vm.TypeRows[0].SetSkipCommand.Execute(null);
    Assert.Contains("Пропустить — 2", vm.SummaryText);
}
```

- [ ] **Step 2: Run, expect FAIL**
- [ ] **Step 3: Implement.** Rows sorted by count descending, then name. `""` and `null` get no row. XAML: a `TabControl` with tabs «Префиксы» (existing grid) and «Типы», reusing the segment button styles.
- [ ] **Step 4: Run all tests, expect PASS**
- [ ] **Step 5:** Update the three docs; commit `feat(clashworks): add type rules table`
- [ ] **Step 6: Manual check in Revit 2023** (not automatable): open a report with a linked model, set one type to «Пропустить», confirm the list, the confirmation dialog counts and the model after auto-fix.
