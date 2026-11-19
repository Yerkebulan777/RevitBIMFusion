# Sheet Section Parameter in Export Names Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Export file names `Лист-{секция}-{№} - {Имя}` take `{секция}` from the sheet's string parameter whose name contains «раздел» and «проект», falling back to the folder code.

**Architecture:** A pure picker in `StringHelper` (unit-tested, linked into the test project already) chooses the value from `(name, value)` pairs. A thin `RevitUtils` helper reads string parameters from a `ViewSheet` and calls the picker. Both processors resolve the section per sheet before `BuildSheetExportName`.

**Tech Stack:** C# 14, Revit API, xUnit (`AutoDimensionModule.Tests`, net8.0).

**Spec:** `docs/superpowers/specs/2026-11-19-sheet-section-parameter-design.md`

## Global Constraints

- Match: `StorageType.String`; name contains «раздел» and «проект», case-insensitive (`StringComparison.OrdinalIgnoreCase`); first non-blank value wins.
- No match or all blank → folder code `ExportRequest.SectionName`.
- `ExportRequest.SectionName` and `IsColorEnabled` (`"STR"`) unchanged.
- Result goes through `GetSafeFileName` (100-char limit) — already inside `BuildSheetExportName`.
- Style: [STYLEGUIDE.md](../../../STYLEGUIDE.md); update `Docs/Export.md` in the same commit.

## Review Focus

- Two parameters with the matching name, the first blank, the second filled → second wins (Task 1 test).
- Value with only whitespace → treated as blank (Task 1 test).
- Name only has «проект» (e.g. `Имя проекта`) → not matched (Task 1 test).
- Upper/mixed-case name (`РАЗДЕЛ ПРОЕКТА`) → matched (Task 1 test).
- Value with unsafe chars (`АР/КР`) → sanitized by `GetSafeFileName`; covered by existing `BuildSheetExportName` tests, no new code.

---

### Task 1: Pure picker

**Files:**

- Modify: `CommonUtils/Helpers/StringHelper.cs`
- Test: `AutoDimensionModule.Tests/StringHelperTests.cs`

**Interfaces:**

- Produces: `public static string? PickProjectSectionValue(IEnumerable<(string Name, string? Value)> stringParameters)` on `StringHelper` — returns the trimmed first non-blank value whose name contains both «раздел» and «проект» (ignore case), else `null`.

- [ ] **Step 1: Write failing tests** in `StringHelperTests`: `PickProjectSectionValueSkipsBlankDuplicate` (`[("BI_штамп_раздел_проекта", " "), ("BI_штамп_раздел_проекта", "АР")]` → `"АР"`), `PickProjectSectionValueIgnoresCase` (`("РАЗДЕЛ ПРОЕКТА","КР")` → `"КР"`), `PickProjectSectionValueRequiresBothWords` (`("Имя проекта","X")`, `("Раздел","Y")` → `null`), `PickProjectSectionValueReturnsNullWhenNoneFilled` (`("раздел проект", null)` → `null`).
- [ ] **Step 2: Run** `dotnet test AutoDimensionModule.Tests --filter PickProjectSectionValue` — Expected: FAIL (method not defined).
- [ ] **Step 3: Implement** `PickProjectSectionValue` in `StringHelper.cs` (two `const` keyword strings, LINQ `FirstOrDefault`, trim).
- [ ] **Step 4: Run** same command — Expected: PASS.
- [ ] **Step 5: Commit** `feat(export): pick project section value from parameters`.

### Task 2: Read from sheet and use in processors

**Files:**

- Modify: `RevitUtils/Helpers/` — new `SheetSectionHelper.cs` (check `RevitUtils/AGENTS.md` first: Revit helpers there are a frozen zone, adding a new file is fine, no edits to existing ones)
- Modify: `DrawingExportModule/Processors/PrinterPdfProcessor.cs:137`, `DrawingExportModule/Processors/DwgExportProcessor.cs:84`
- Modify: `Docs/Export.md:80-87`

**Interfaces:**

- Consumes: `StringHelper.PickProjectSectionValue` (Task 1).
- Produces: `public static string ResolveSection(this ViewSheet sheet, string folderSection)` — enumerates `sheet.Parameters`, keeps `StorageType.String`, passes `(Definition.Name, AsString())` to the picker, returns the value or `folderSection`.

- [ ] **Step 1: Implement** `SheetSectionHelper.ResolveSection` as above.
- [ ] **Step 2: PDF:** in `TryPrintSingleSheet`, replace `sectionName` with `viewSheet.ResolveSection(sectionName)` at the `BuildSheetExportName` call (the `viewSheet` is already resolved there).
- [ ] **Step 3: DWG:** in `TryExportSingleSheet`, get `doc.GetElement(sheet.ElementId) as ViewSheet`; section = `viewSheet?.ResolveSection(sectionName) ?? sectionName`.
- [ ] **Step 4: Docs:** in `Docs/Export.md` «Секция:» line describe the parameter lookup (keywords, first filled, fallback to folder ISO code).
- [ ] **Step 5: Verify:** `dotnet build -c "Debug.R23" -warnaserror` and `dotnet test AutoDimensionModule.Tests` — Expected: build 0 warnings, tests PASS.
- [ ] **Step 6: Manual check in Revit 2023:** export PDF and DWG of a model with the parameter filled on some sheets and blank on others; names use the parameter value or the folder code accordingly.
- [ ] **Step 7: Commit** `feat(export): use sheet section parameter in export file names`.
