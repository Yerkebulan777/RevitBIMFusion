# Element Data Export — Markdown Aggregate (design)

**Replaces:** `Docs/superpowers/element-data-export-spec.md` (SQLite-based, TODO #14). That spec is superseded by this one — SQLite is dropped in favor of a dependency-free aggregated Markdown report, sized for direct LLM consumption rather than per-element SQL analysis.

## Purpose

Give a fast, no-dependency snapshot of a Revit model's element composition, aggregated so an LLM (or a human) can read the whole thing at once — not a full per-element/per-parameter dump (that was the old SQLite design's ~2M-row scale problem).

## Format

Single Markdown file, one per exported model: `06_DATA/{revitFileName}.md`.

```md
# Element Data Export

- export_time: 2026-07-03T12:00:00Z
- revit_file: building.rvt
- total_elements: 4213

| category | type | count | parameters |
|---|---|---|---|
| Walls | Generic - 200mm | 340 | Comments, Fire Rating, Mark |
| Doors | Single-Flush 900x2100 | 52 | Comments, Mark, Fire Rating |
```

- Header block: `export_time` (UTC, ISO 8601), `revit_file` (file name only, not full path), `total_elements` (sum of all group counts).
- Table grouped by `(CategoryName, TypeName)`.
- `count` — number of elements in the group.
- `parameters` — comma-joined, de-duplicated, sorted parameter **names** seen on elements in that group. No values — this is a schema/shape summary, not a data dump.
- Rows sorted by `count` descending.
- `export_version` and per-element/per-parameter rows are dropped from the old design — not needed for an aggregate.

## Dependencies

No package. `Microsoft.Data.Sqlite` is removed:
- `Directory.Packages.props` — drop `Microsoft.Data.Sqlite` `PackageVersion`.
- `ExportModule/ExportModule.csproj` — drop the `PackageReference`.

Output written via `File.WriteAllText` (stdlib only).

## Code

`ExportModule/Services/ElementDataExporter.cs` rewritten:

```csharp
public sealed class ElementDataExporter(ILogger<ElementDataExporter> logger)
{
    public void Export(Document doc, string outputPath)
    {
        // single FilteredElementCollector pass, key = (CategoryName, TypeName)
        // value = (count, HashSet<string> paramNames)
        // sort by count desc, write markdown via File.WriteAllText
    }
}
```

- Category scope is restricted to `ParameterFilterElement.GetAllFilterableCategories()` — the Revit-standard "user-filterable" category set, excluding internal/system categories that would otherwise pollute the aggregate. Build an `ElementMulticategoryFilter` from that category-id collection and pass it to the collector.
- Collector built via `Nice3point.Revit.Extensions` (`Nice3point.Revit.Extensions`, https://github.com/Nice3point/RevitExtensions — already a project dependency, see `RevitUtils/Helpers/ViewHelper.cs:272`'s `doc.CollectElements()` pattern), not raw `new FilteredElementCollector(doc)`: `doc.CollectElements().WherePasses(multicategoryFilter).WhereElementIsNotElementType()`.
- Grouping key: `element.Category?.Name ?? "Uncategorized"`, `element.Name`/type name via existing type-name lookup (`Element.GetTypeId()` → `Document.GetElement` → `.Name`, matching what the current exporter already resolves for `type_name`).
- Parameter names collected via `element.Parameters` (existing enumeration already used for the `parameters` table) — only `.Definition.Name` is kept, no value/storage-type extraction needed anymore.
- No geometry (`volume`, `area`, `bounding_box_volume`) — not part of the aggregate, and computing it added cost with no consumer in this design.
- `ExportRequest.ExportFolderName` for `ExportType.Data` stays `"06_DATA"` — no change there.
- Output extension changes from `.sqlite`/whatever the current path builder used to `.md`. Check `TaskExecutor`/`ExportCoordinator` for where the output path/extension is constructed for `ExportType.Data` and update it there.

## Error handling

Unchanged from current design: exceptions propagate up to `TaskExecutor`/`WorkerCommandHandler`, which already catch and convert to `ResultFile.Failed`. No new error paths introduced.

## Testing

One `Assert`-based self-check (per `ponytail` convention) covering the pure grouping/formatting logic — no Revit API, no fixtures:
- Extract the grouping+markdown-formatting step into a small testable method (e.g. taking a flat list of `(category, type, paramNames)` tuples instead of live Revit elements) so it can run outside Revit.
- Test asserts: correct grouping by `(category, type)`, correct count, correct de-duplicated/sorted parameter list, correct sort order (count desc).

## Docs to update in the same change

- `Docs/superpowers/element-data-export-spec.md` — mark superseded, point to this file (or delete and fold the historical note into this doc — implementer's call, keep it small).
- `Docs/BimPluginContract.md` §"Поддерживаемые команды" — `DATA` row description already says "Export element data snapshot to SQLite" — update to reflect Markdown output.
- `WorkerBridge/AGENTS.md` — no functional change needed there (still references `DATA` in `_commandMap`, format detail lives in the contract doc).

## Out of scope

- Incremental/partial export — full recompute every run, same as before (per-model, not per-element diffing).
- Any per-element or per-parameter-value detail — that requirement is explicitly dropped in favor of the aggregate.
- Multi-slice aggregation (by Level, by Workset) — not requested; add later if needed (YAGNI).
