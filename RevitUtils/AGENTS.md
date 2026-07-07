# RevitUtils — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

## RevitUtils — Do Not Delete Existing Files

**Do not delete existing files in `RevitUtils/` (`Commands/`, `Helpers/`, `Failures/`, `Models/`).**

Even if code looks unused because there are no external callers, keep it as-is.
Reason: this is the stable helper layer that works across all supported Revit versions (2019-2026).
Files may be required for compatibility with older projects.

> **Allowed:**
> - Add **new** helpers when the required API does not exist in `Nice3point.RevitExtensions`.
> - Refactor existing helpers to improve readability, remove duplication, or add null checks.
> - Add `ILogger` to helpers for diagnostics.
> - Update code for new Revit versions by adding `#if` sections or replacing deprecated APIs.
>
> **Forbidden:**
> - Delete whole files, even if they appear unused.
> - Rename classes or methods without preserving backward compatibility through an `Obsolete` attribute and forwarding.

## Wrapper methods and extension methods

`RevitUtils` — стабилизационный слой. Поэтому здесь легитимны wrapper-методы, если они удовлетворяют одному из исключений в [CODESTYLEGUIDE.md → Wrapper methods](../CODESTYLEGUIDE.md#wrapper-methods) — обычно это **cross-version stability** (форвард вызова в `Nice3point.RevitExtensions` API) или **interface contract** (`ICommandHandler`, `IExternalCommand`, `IDisposable`, `IFailuresPreprocessor` и т.п.).

Каждый такой wrapper-метод помечается `// WHY: <контракт | version-stability>`-комментарием на русском. Без комментария — нарушение (правило см. в [`// WHY:`-комментарии](../CODESTYLEGUIDE.md#why-комментарии-для-wrapper-методов-и-wrapper-классов)).

**Запрещено**, даже в стабилизационном слое:
- Extension-метод с отброшенным `this`-получателем (`_`):

  ```csharp
  // ✗ — не extension-метод, а статический вызов, наряженный под extension
  public static THandler ResolveHandler<THandler>(this ExternalCommandData _)
      where THandler : class, ICommandHandler
      => HandlerRegistry.Resolve<THandler>();
  ```

  Это wrapper-метод, притворяющийся extension-методом. Перепишите как прямой вызов `HandlerRegistry.Resolve<THandler>()` в `RevitCommand.ExecuteCore` или подобном — и замените extension на `using static HandlerRegistry;` или прямую ссылку.

- Wrapper-метод с типом возврата, совпадающим с типом свойства, и без добавленной логики: `public static ElementId GetSortingParameterId(BrowserOrganization org) => org.SortingParameterId;` — inline в единственный call site, удалите метод.

---

Commands and Revit API helpers. All classes are stateless and are used directly, either as static methods or through DI as singleton/transient services.

> ## RevitUtils Must Use Nice3point.RevitExtensions
>
> **Strict rule:** before writing any code in `RevitUtils`, first check whether [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions) already provides the API.
> If the library provides it, use the library instead of writing manual wrapper code.
>
> ### Practical Meaning
>
> | Instead of this manual code | Use this library API |
> |---|---|
> | `element.LookupParameter(name)` + `null` check + type lookup | `element.FindParameter(name)` — searches both instance and type |
> | `doc.GetElement(id) as T` | `id.ToElement<T>(doc)` — generic, no cast |
> | `new ElementId((int)BuiltInParameter.X)` | `((BuiltInParameter)X).ToElementId()` |
> | `new FilteredElementCollector(doc).OfClass(typeof(T))` | `doc.CollectElements().OfClass<T>()` |
> | `UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Millimeters)` | `v.ToMillimeters()` |
> | `param.AsInteger() == 1` | `param.AsBool()` |
> | `param.Set(true ? 1 : 0)` | `param.Set(bool)` or `param.Set(Color)` |
>
> Full quick reference: [CONTRIBUTING.md → Libraries](../CONTRIBUTING.md#libraries-prefer-project-dependencies-to-manual-code).
>
> Repository: [github.com/Nice3point/RevitExtensions](https://github.com/Nice3point/RevitExtensions)
>
> **Outside this layer:** modules must call RevitUtils instead of duplicating Revit API patterns. If `ExportModule` or `RevitBIMFusion` needs Revit API logic, add a helper here instead of copying the pattern.

## Commands (`Commands/`)

| File | Type | Purpose |
|------|------|---------|
| `RevitCommand.cs` | Generic class | Revit `IExternalCommand` wrapper; creates `CommandContext` (requires active UI document), resolves `THandler : ICommandHandler`, catches exceptions. Wraps every command body in `ToolkitResolveScope` |
| `ICommandHandler.cs` | Interface | `Execute(CommandContext, out string message) → Result` — for commands that require an active document |
| `CommandContext.cs` | Record | Immutable snapshot: `Document`, `UiDocument`, `ActiveView`, `Selection`. Throws `InvalidOperationException` when `ActiveUIDocument` is null |
| `RevitApplicationCommand.cs` | Generic class | Base for commands that do **not** require an active UI document. Resolves `THandler : IApplicationCommandHandler` and passes `ExternalCommandData` directly — no `CommandContext.Create()` call. Used by `WorkerCommand` |
| `IApplicationCommandHandler.cs` | Interface | `Execute(ExternalCommandData, out string message) → Result` — handler contract for commands that open their own documents (e.g. Worker) |

> These types were moved from `CommonUtils.Commands` as part of the migration to Revit-free CommonUtils.

### Usage Pattern — document-dependent command

```csharp
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : RevitCommand<MyHandler>;

public sealed class MyHandler(ILogger<MyHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // context.Document, context.UiDocument, context.ActiveView, context.Selection
        message = "Done";
        return Result.Succeeded;
    }
}
```

### Usage Pattern — command that opens its own document

Use when the command must run even when no Revit project is open (e.g. Worker):

```csharp
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : RevitApplicationCommand<MyHandler>;

public sealed class MyHandler(ILogger<MyHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        // commandData.Application — open documents yourself via OpenAndActivateDocument
        message = "Done";
        return Result.Succeeded;
    }
}
```

## Geometry

| Class | Purpose |
|-------|---------|
| `GeometryHelper` | Element geometry, solids, bounding boxes |
| `SolidHelper` | Solid operations: volume, intersections, boolean operations |
| `VectorHelper` | XYZ vector operations: normalization, angles, projections |

## Parameters

| Class | Purpose |
|-------|---------|
| `ParameterHelper` | Get/set parameters by name or `BuiltInParameter` |

## Views and Sheets

| Class | Purpose |
|-------|---------|
| `ViewHelper` | Find views by type, name, level |
| `SheetModelHelper` | Build `SheetModel` from sheets |
| `ScheduleHelper` | Schedule export and schedule helpers |
| `SheetModel` | DTO: sheet + placed views |
| `SheetValidation` | `HasRequiredSheetName` — validates a sheet has a non-empty name, appends a formatted error otherwise |
| `SheetSortingService` / `SheetBrowserComparer` | Sorts sheets by Project Browser order (folder groups → sorting parameter → sheet number → name); conditional compilation selects the current R2026 parameter-path API |

## Families and Types

| Class | Purpose |
|-------|---------|
| `FamilyHelper` | Load, find, insert families |
| `FamilyLoadOptions` | `IFamilyLoadOptions` strategy for loading |
| `ElementTypeHelper` | Find and duplicate element types |

## Categories and Collectors

| Class | Purpose |
|-------|---------|
| `CategoryHelper` | Get categories, check visibility |
| `CollectorHelper` | Shortcut methods for `FilteredElementCollector` |

## Levels and Groups

| Class | Purpose |
|-------|---------|
| `LevelHelper` | Find nearest level, create levels |
| `GroupHelper` | Ungroup and create groups |

## Links and Worksets

| Class | Purpose |
|-------|---------|
| `LinkHelper` | Load/reload/status for linked RVT files. `CheckAndRemoveUnloadedLinks` is public and called by `TaskExecutor.Execute` after every headless document open (drops unloaded overlay links, reloads unloaded attachments). `InsertRevitLinks` is unused outside this file. |
| `RevitWorksetHelper` | Worksets and worksharing |

## Transactions

| Class | Purpose |
|-------|---------|
| `TransactionHelper` | `CreateTransaction(doc, name, action)` — runs `action` inside a transaction with commit/rollback and logging; `CanCreateTransaction(doc)` guard |

## Hosting (`Hosting/`)

| Class | Purpose |
|-------|---------|
| `AssemblyResolver` | Resolves DLL version conflicts caused by other Revit add-ins loading older copies of `Microsoft.Extensions.Logging`, `System.Diagnostics.DiagnosticSource`, etc. into the shared `AppDomain`. `Install()` is idempotent and is called once from `Application.OnStartup()` **before** `AppServices.Initialize()` (logging transitively needs the correct versions). |

## Diagnostics

| Class | Purpose |
|-------|---------|
| `RevitProcessWatchdog` | Kill-timer on Revit idle: accumulates continuous idle-with-responding via `UIApplication.Idling`, resets when Revit resumes work or `!Responding`, kills the process at 30 minutes. `TaskExecutionWatch` was removed (it was a thin shim over this class). |

## Units

`UnitManager` converts between Revit internal units and UI units (`ForgeTypeId` vs `DisplayUnitType` for pre-2021).

## Failures and Dialogs

| Class | Purpose |
|-------|---------|
| `WarningSwallower` | `IFailuresPreprocessor` that suppresses transaction warnings |
| `FailureService` | High-level wrapper over `FailuresAccessor` |
| `FailureHandlingCompatibility` | Cross-version helpers for pre/post Revit 2024 API |
| `RevitDialogMonitor` | Worker dialog monitor. Logs Revit event metadata and actual Win32 buttons, keeps the real dialog visible for five seconds, then clicks the preferred, default, or only safe button. |
| `RevitDialogHandler` | Legacy `OverrideResult` helper retained for public compatibility. Worker no longer uses it because the event fires before the dialog becomes visible. |

### Dialog handling reference

When changing dialog detection or button selection, compare the implementation with the proven
[RevitBatchProcessor scripts](https://github.com/bvn-architecture/RevitBatchProcessor/tree/master/BatchRvtUtil/Scripts).

Intentional differences:

- RevitBIMFusion waits five seconds after the real window appears; RevitBatchProcessor polls and clicks immediately.
- Known TaskDialog choices use their control IDs (`1001`/`1002`); other dialogs prefer the actual Win32 default button, so selection does not depend on UI language.
- `TaskDialog_Unresolved_References` recognizes the English and Russian "Ignore" button text because both Win32 buttons report control ID `0`.
- Ambiguous dialogs remain open for manual input instead of guessing.
- RevitBatchProcessor contains incorrect `aceptarButtons[0]` indexing in the `closeLocalButtons` branches; do not copy those lines.

## Miscellaneous

| Class | Purpose |
|-------|---------|
| `RevitFileHelper` | Revit file helpers: path parsing, version checks |
| `FilePathHelper` | Export file paths |
| `ClashHelper` | Geometric clash detection |
