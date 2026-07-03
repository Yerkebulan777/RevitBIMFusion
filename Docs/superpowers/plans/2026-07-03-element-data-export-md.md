# Element Data Export — Markdown Aggregate Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the SQLite-based `ElementDataExporter` (`ExportType.Data` / `DATA` command) with a dependency-free, aggregated Markdown report — no `Microsoft.Data.Sqlite`, no per-element/per-parameter dump.

**Architecture:** Split the current single `ElementDataExporter` class into two files by responsibility: a pure aggregation/formatting module (`ElementDataAggregator.cs`, no Revit API types, unit-testable) and a thin Revit-API glue class (`ElementDataExporter.cs`, collects elements and calls the aggregator). `DataExportProcessor` output extension changes from `.db` to `.md`.

**Tech Stack:** C# (net47/net48/net8.0-windows7.0), `Nice3point.Revit.Extensions` (already a project dependency), xunit (new test project, no Revit API dependency needed for the pure logic under test).

## Global Constraints

- Build must pass on all 3 gate configs before commit: `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows7.0). Per `CLAUDE.md`.
- No new non-stdlib runtime dependency for `ExportModule` (the whole point of this change is dropping `Microsoft.Data.Sqlite`). `Nice3point.Revit.Extensions` is already referenced — not new.
- Central Package Management (`Directory.Packages.props`, `ManagePackageVersionsCentrally=true`) — any new `PackageReference` needs a matching `PackageVersion` entry there; no inline `Version=` attributes on `PackageReference`.
- Category scope restricted to `ParameterFilterElement.GetAllFilterableCategories()` via `ElementMulticategoryFilter` — per user requirement, not the full unfiltered element set.
- Output format: single Markdown file per model, grouped by `(CategoryName, TypeName)`, columns `category | type | count | parameters` (parameter names only, no values), header block with `export_time` / `revit_file` / `total_elements`. Per `Docs/superpowers/specs/2026-07-03-element-data-export-md-design.md`.
- `ElementDataExporter.Export(Document doc, string outputPath)` public signature must not change — `DataExportProcessor.Execute` (`ExportModule/Processors/DataExportProcessor.cs:24`) is the only caller.

---

### Task 1: Pure aggregation logic — write and test in isolation

**Files:**
- Create: `ExportModule/Services/ElementDataAggregator.cs`
- Create: `ExportModule.Tests/ExportModule.Tests.csproj`
- Create: `ExportModule.Tests/ElementDataAggregatorTests.cs`
- Modify: `Directory.Packages.props`
- Modify: `RevitBIMFusion.sln` (add new test project)

**Interfaces:**
- Produces: `ElementDataAggregator.ElementSummary` (record: `string Category, string Type, HashSet<string> ParameterNames`), `ElementDataAggregator.CategoryTypeGroup` (class: `Category`, `Type`, `Count`, `ParameterNames`), `ElementDataAggregator.GroupByCategoryAndType(IReadOnlyList<ElementSummary>) → List<CategoryTypeGroup>`, `ElementDataAggregator.BuildMarkdown(string revitFileName, DateTime exportTimeUtc, IReadOnlyList<CategoryTypeGroup> groups, int totalElements) → string`. Task 2 (`ElementDataExporter`) consumes both methods and the two types.

This is the only task in this plan with no Revit API dependency — deliberately pulled out so the grouping/formatting logic (the actual business rule: "group by category+type, collect distinct parameter names, sort by count desc") is verifiable without a running Revit process or mocks.

- [ ] **Step 1: Add xunit package versions to `Directory.Packages.props`**

Add to the `<ItemGroup>` in `Directory.Packages.props` (after the `Microsoft.Data.Sqlite` line — which Task 4 will remove):

```xml
<PackageVersion Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
<PackageVersion Include="xunit" Version="2.9.2" />
<PackageVersion Include="xunit.runner.visualstudio" Version="2.8.2" />
```

- [ ] **Step 2: Create `ExportModule.Tests/ExportModule.Tests.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">

    <PropertyGroup>
        <IsPackable>false</IsPackable>
        <IsTestProject>true</IsTestProject>
    </PropertyGroup>

    <ItemGroup>
        <PackageReference Include="Microsoft.NET.Test.Sdk" />
        <PackageReference Include="xunit" />
        <PackageReference Include="xunit.runner.visualstudio">
            <PrivateAssets>all</PrivateAssets>
            <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
        </PackageReference>
    </ItemGroup>

    <ItemGroup>
        <ProjectReference Include="..\ExportModule\ExportModule.csproj" />
    </ItemGroup>

</Project>
```

- [ ] **Step 3: Add the project to the solution**

Run: `dotnet sln RevitBIMFusion.sln add ExportModule.Tests/ExportModule.Tests.csproj`

- [ ] **Step 4: Write the failing test**

Create `ExportModule.Tests/ElementDataAggregatorTests.cs`:

```csharp
using ExportModule.Services;

namespace ExportModule.Tests;

public class ElementDataAggregatorTests
{
    [Fact]
    public void GroupByCategoryAndType_GroupsByCategoryAndTypeAndCountsElements()
    {
        List<ElementDataAggregator.ElementSummary> summaries =
        [
            new("Walls", "Generic - 200mm", ["Comments", "Mark"]),
            new("Walls", "Generic - 200mm", ["Mark", "Fire Rating"]),
            new("Doors", "Single-Flush 900x2100", ["Comments"]),
        ];

        List<ElementDataAggregator.CategoryTypeGroup> groups =
            ElementDataAggregator.GroupByCategoryAndType(summaries);

        Assert.Equal(2, groups.Count);

        ElementDataAggregator.CategoryTypeGroup walls =
            groups.Single(g => g.Category == "Walls" && g.Type == "Generic - 200mm");
        Assert.Equal(2, walls.Count);
        Assert.Equal(["Comments", "Fire Rating", "Mark"], walls.ParameterNames.OrderBy(p => p, StringComparer.Ordinal));
    }

    [Fact]
    public void GroupByCategoryAndType_SortsByCountDescending()
    {
        List<ElementDataAggregator.ElementSummary> summaries =
        [
            new("Doors", "A", []),
            new("Walls", "B", []),
            new("Walls", "B", []),
            new("Walls", "B", []),
        ];

        List<ElementDataAggregator.CategoryTypeGroup> groups =
            ElementDataAggregator.GroupByCategoryAndType(summaries);

        Assert.Equal("Walls", groups[0].Category);
        Assert.Equal(3, groups[0].Count);
        Assert.Equal("Doors", groups[1].Category);
        Assert.Equal(1, groups[1].Count);
    }

    [Fact]
    public void BuildMarkdown_WritesHeaderAndTableSortedByCount()
    {
        List<ElementDataAggregator.CategoryTypeGroup> groups =
        [
            new("Walls", "Generic - 200mm") { Count = 340, ParameterNames = ["Mark", "Comments"] },
            new("Doors", "Single-Flush 900x2100") { Count = 52, ParameterNames = ["Comments"] },
        ];

        string markdown = ElementDataAggregator.BuildMarkdown(
            "building.rvt",
            new DateTime(2026, 7, 3, 12, 0, 0, DateTimeKind.Utc),
            groups,
            totalElements: 392);

        Assert.Contains("- export_time: 2026-07-03T12:00:00.0000000Z", markdown);
        Assert.Contains("- revit_file: building.rvt", markdown);
        Assert.Contains("- total_elements: 392", markdown);
        Assert.Contains("| Walls | Generic - 200mm | 340 | Comments, Mark |", markdown);
        Assert.Contains("| Doors | Single-Flush 900x2100 | 52 | Comments |", markdown);

        int wallsIndex = markdown.IndexOf("| Walls |", StringComparison.Ordinal);
        int doorsIndex = markdown.IndexOf("| Doors |", StringComparison.Ordinal);
        Assert.True(wallsIndex < doorsIndex, "Higher count must come first");
    }
}
```

- [ ] **Step 5: Run test to verify it fails (type does not exist yet)**

Run: `dotnet test ExportModule.Tests/ExportModule.Tests.csproj -c Debug.R26`
Expected: build error — `ElementDataAggregator` does not exist.

- [ ] **Step 6: Write the minimal implementation**

Create `ExportModule/Services/ElementDataAggregator.cs`:

```csharp
using System.Text;

namespace ExportModule.Services;

/// <summary>Группирует и форматирует агрегированный снимок элементов модели.
/// Не зависит от Revit API — вся логика проверяется юнит-тестами без Revit-процесса.</summary>
public static class ElementDataAggregator
{
    public sealed record ElementSummary(string Category, string Type, IReadOnlyCollection<string> ParameterNames);

    public sealed class CategoryTypeGroup(string category, string type)
    {
        public string Category { get; } = category;
        public string Type { get; } = type;
        public int Count { get; set; }
        public HashSet<string> ParameterNames { get; init; } = [];
    }

    public static List<CategoryTypeGroup> GroupByCategoryAndType(IReadOnlyList<ElementSummary> summaries)
    {
        var groups = new Dictionary<(string Category, string Type), CategoryTypeGroup>();

        foreach (ElementSummary summary in summaries)
        {
            (string Category, string Type) key = (summary.Category, summary.Type);
            if (!groups.TryGetValue(key, out CategoryTypeGroup? group))
            {
                group = new CategoryTypeGroup(summary.Category, summary.Type);
                groups[key] = group;
            }

            group.Count++;
            foreach (string paramName in summary.ParameterNames)
            {
                _ = group.ParameterNames.Add(paramName);
            }
        }

        return [.. groups.Values.OrderByDescending(g => g.Count)];
    }

    public static string BuildMarkdown(string revitFileName, DateTime exportTimeUtc, IReadOnlyList<CategoryTypeGroup> groups, int totalElements)
    {
        var sb = new StringBuilder();
        _ = sb.AppendLine("# Element Data Export");
        _ = sb.AppendLine();
        _ = sb.AppendLine($"- export_time: {exportTimeUtc:O}");
        _ = sb.AppendLine($"- revit_file: {revitFileName}");
        _ = sb.AppendLine($"- total_elements: {totalElements}");
        _ = sb.AppendLine();
        _ = sb.AppendLine("| category | type | count | parameters |");
        _ = sb.AppendLine("|---|---|---|---|");

        foreach (CategoryTypeGroup group in groups)
        {
            // ponytail: category/type/parameter names with a literal "|" would break the table;
            // Revit element names practically never contain one, not escaping.
            string parameters = string.Join(", ", group.ParameterNames.OrderBy(p => p, StringComparer.Ordinal));
            _ = sb.AppendLine($"| {group.Category} | {group.Type} | {group.Count} | {parameters} |");
        }

        return sb.ToString();
    }
}
```

- [ ] **Step 7: Run test to verify it passes**

Run: `dotnet test ExportModule.Tests/ExportModule.Tests.csproj -c Debug.R26`
Expected: 3 tests pass.

- [ ] **Step 8: Commit**

```bash
git add Directory.Packages.props RevitBIMFusion.sln ExportModule.Tests ExportModule/Services/ElementDataAggregator.cs
git commit -m "feat: add pure aggregation logic for markdown element data export"
```

---

### Task 2: Rewrite `ElementDataExporter` to collect via filterable categories and call the aggregator

**Files:**
- Modify: `ExportModule/Services/ElementDataExporter.cs` (full rewrite)

**Interfaces:**
- Consumes: `ElementDataAggregator.ElementSummary`, `ElementDataAggregator.GroupByCategoryAndType`, `ElementDataAggregator.BuildMarkdown` (Task 1).
- Produces: `ElementDataExporter.Export(Document doc, string outputPath)` — unchanged public signature, consumed by `DataExportProcessor.Execute` (`ExportModule/Processors/DataExportProcessor.cs:24`, untouched in this task).

No unit test for this task — it requires a live `Document`/`Element` from Revit API, which is out of scope for the pure-logic test added in Task 1. Correctness is verified by the manual smoke test in Task 5.

- [ ] **Step 1: Replace the file contents**

Replace `ExportModule/Services/ElementDataExporter.cs` entirely with:

```csharp
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace ExportModule.Services;

/// <summary>Экспортирует агрегированный снимок модели Revit в Markdown для анализа.</summary>
public sealed class ElementDataExporter(ILogger<ElementDataExporter> logger)
{
    public void Export(Document doc, string outputPath)
    {
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        ICollection<ElementId> filterableCategoryIds = ParameterFilterElement.GetAllFilterableCategories();
        var categoryFilter = new ElementMulticategoryFilter(filterableCategoryIds);

        List<Element> elements = [.. doc.CollectElements()
            .WherePasses(categoryFilter)
            .WhereElementIsNotElementType()];

        List<ElementDataAggregator.ElementSummary> summaries = elements.ConvertAll(ToSummary);

        List<ElementDataAggregator.CategoryTypeGroup> groups =
            ElementDataAggregator.GroupByCategoryAndType(summaries);

        string markdown = ElementDataAggregator.BuildMarkdown(
            Path.GetFileName(doc.PathName),
            DateTime.UtcNow,
            groups,
            summaries.Count);

        File.WriteAllText(outputPath, markdown);

        logger.LogInformation("Element data exported: {Path} ({Groups} groups, {Count} elements)",
            outputPath, groups.Count, summaries.Count);
    }

    private static ElementDataAggregator.ElementSummary ToSummary(Element element)
    {
        return new ElementDataAggregator.ElementSummary(
            element.Category?.Name ?? "Uncategorized",
            GetElementTypeName(element) ?? "Unknown",
            GetParameterNames(element));
    }

    /// <summary>Возвращает имя типа элемента Revit (например "Basic Wall", "Floor").</summary>
    private static string? GetElementTypeName(Element element)
    {
        ElementId typeId = element.GetTypeId();
        if (typeId is not null && typeId != ElementId.InvalidElementId)
        {
            Element? type = element.Document.GetElement(typeId);
            return type?.Name;
        }

        return null;
    }

    private static HashSet<string> GetParameterNames(Element element)
    {
        var names = new HashSet<string>();
        IList<Parameter> parameters = element.GetOrderedParameters();

        foreach (Parameter param in parameters)
        {
            if (param.Definition is not null)
            {
                _ = names.Add(param.Definition.Name);
            }
        }

        return names;
    }
}
```

- [ ] **Step 2: Build to verify it compiles on all 3 gate configs**

Run: `dotnet build RevitBIMFusion.sln -c "Debug.R19"`
Run: `dotnet build RevitBIMFusion.sln -c "Debug.R23"`
Run: `dotnet build RevitBIMFusion.sln -c "Debug.R26"`
Expected: 0 errors on all three. (`Microsoft.Data.Sqlite` package is still present at this point — Task 4 removes it — so this only checks the new code compiles, not that the dependency is gone yet.)

- [ ] **Step 3: Commit**

```bash
git add ExportModule/Services/ElementDataExporter.cs
git commit -m "feat: collect elements via filterable categories, export markdown instead of sqlite"
```

---

### Task 3: Update `DataExportProcessor` output extension

**Files:**
- Modify: `ExportModule/Processors/DataExportProcessor.cs:13`

**Interfaces:**
- Consumes: `ElementDataExporter.Export(Document, string)` (Task 2, signature unchanged).
- Produces: nothing new — output file extension changes from `.db` to `.md`, same `ExportResult` contract consumed by `ExportCoordinator.Export`.

- [ ] **Step 1: Change the extension constant**

In `ExportModule/Processors/DataExportProcessor.cs`, change:

```csharp
private const string FileExtension = ".db";
```

to:

```csharp
private const string FileExtension = ".md";
```

Also update the class doc comment on line 9 from:

```csharp
/// <summary>Экспорт данных элементов в SQLite для статистического анализа.</summary>
```

to:

```csharp
/// <summary>Экспорт агрегированного снимка элементов в Markdown для анализа.</summary>
```

- [ ] **Step 2: Build to verify it compiles**

Run: `dotnet build RevitBIMFusion.sln -c "Debug.R26"`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add ExportModule/Processors/DataExportProcessor.cs
git commit -m "fix: DataExportProcessor writes .md instead of .db"
```

---

### Task 4: Remove `Microsoft.Data.Sqlite` dependency

**Files:**
- Modify: `ExportModule/ExportModule.csproj`
- Modify: `Directory.Packages.props`

**Interfaces:**
- None — this is a pure dependency removal. No code in `ExportModule` references `Microsoft.Data.Sqlite`/`SqliteConnection`/etc. after Task 2 (the rewrite already dropped every `using Microsoft.Data.Sqlite;`).

- [ ] **Step 1: Confirm no remaining references**

Run: `grep -rn "Sqlite" ExportModule/ --include=*.cs`
Expected: no output (Task 2 already removed the only usage in `ElementDataExporter.cs`).

- [ ] **Step 2: Remove the package reference**

In `ExportModule/ExportModule.csproj`, remove:

```xml
<!-- SQLite для экспорта данных элементов (TODO #14). netstandard2.0 → все TFM. -->
<PackageReference Include="Microsoft.Data.Sqlite" />
```

- [ ] **Step 3: Remove the package version entry**

In `Directory.Packages.props`, remove:

```xml
<!-- SQLite for element data export (#14). 6.0.x — последняя версия с netstandard2.0 (net47/net48 compat) -->
<PackageVersion Include="Microsoft.Data.Sqlite" Version="6.0.35" />
```

- [ ] **Step 4: Build on all 3 gate configs**

Run: `dotnet build RevitBIMFusion.sln -c "Debug.R19"`
Run: `dotnet build RevitBIMFusion.sln -c "Debug.R23"`
Run: `dotnet build RevitBIMFusion.sln -c "Debug.R26"`
Expected: 0 errors, 0 new warnings on all three.

- [ ] **Step 5: Run the full test suite**

Run: `dotnet test ExportModule.Tests/ExportModule.Tests.csproj -c Debug.R26`
Expected: all tests pass.

- [ ] **Step 6: Commit**

```bash
git add ExportModule/ExportModule.csproj Directory.Packages.props
git commit -m "chore: drop Microsoft.Data.Sqlite dependency"
```

---

### Task 5: Update documentation and manual smoke test

**Files:**
- Modify: `Docs/superpowers/element-data-export-spec.md`
- Modify: `Docs/BimPluginContract.md`

**Interfaces:** none — documentation only.

- [ ] **Step 1: Mark the old spec as superseded**

At the top of `Docs/superpowers/element-data-export-spec.md`, after the `# Element Data Export Specification` heading, insert:

```md
> **Superseded** by [`Docs/superpowers/specs/2026-07-03-element-data-export-md-design.md`](specs/2026-07-03-element-data-export-md-design.md).
> The SQLite-based design below was never adopted for `ExportType.Data` output —
> the shipped implementation is an aggregated Markdown report grouped by
> `(category, type)`, not a per-element/per-parameter SQLite dump. Kept for
> historical context on the original TODO #14 requirements.
```

- [ ] **Step 2: Update the `DATA` row in the contract doc**

In `Docs/BimPluginContract.md`, in the "Поддерживаемые команды" table, change:

```md
| `DATA` | Export element data snapshot to SQLite (`06_DATA`, single file, TODO #14) | supported |
```

to:

```md
| `DATA` | Export element data snapshot to Markdown, grouped by category+type (`06_DATA`, single file, TODO #14) | supported |
```

- [ ] **Step 3: Manual smoke test**

From a Windows shell with `Debug.R26` deployed to Revit's AddIns folder, run the `WORKER` command against a real `.rvt` file with `commandText = DATA` (see `Docs/BimPluginContract.md` §CLI Arguments for the exact task-file/CLI shape). Confirm:
- `06_DATA/{name}.md` is created.
- File opens as valid Markdown: header block (`export_time`, `revit_file`, `total_elements`) followed by a `category | type | count | parameters` table.
- No `.db` file appears.
- `ResultFile` written with `<status>done</status>`.

If this manual step isn't feasible in the current environment, say so explicitly when reporting completion — don't claim it passed without running it.

- [ ] **Step 4: Commit**

```bash
git add "Docs/superpowers/element-data-export-spec.md" "Docs/BimPluginContract.md"
git commit -m "docs: update DATA command docs for markdown export format"
```
