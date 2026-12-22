# Style Guide

## Priorities

Apply in order. A higher rule wins on conflict. The order only settles conflicts; it does not make any rule optional.

1. **Clear** — the solution is obvious at a glance. Names and conditions explain themselves.
2. **Simple** — few branches, helpers and abstractions.
3. **Stable** — correct and predictable on every supported target (`net47`, `net48`, `net8.0-windows`) and Revit version. Working on all targets beats elegant on one. Tests are the exception: `net8.0` only ([AGENTS.md → Tests](AGENTS.md#tests)).
4. **Efficient** — one pass, local decisions, no unnecessary allocations. Optimize proven hot paths only.

Never trade correctness for a shorter algorithm. Prefer the standard library and proven patterns; invent a custom scheme only when they do not fit.

### One pass beats several passes

When one loop with `if` / `else if` / `else` can produce the result, use one loop. Decide as you go from the current item and its neighbours (`idx`, `count`, previous and next items) instead of collecting flags in pass 1 and applying them in pass 2. Use an extra pass only when one pass would be harder to read, wrong, or clearly more expensive.

```csharp
// ✓ one pass, decided from idx and neighbours
if (length > width) kind = Long;
else if (idx == 0 && (count == 1 || next.Length > width)) kind = Terminal;
else if (idx == end && prev.Length > width) kind = Terminal;
else kind = Row;

// ✗ find group end, XOR chain edges, third loop to fill kinds
```

## Version support

- **Revit 2019 gets the Export commands only. Revit 2023 and newer get every command.**
- Gate user-facing availability at compile time: `#if !REVIT2019` around the AutoDim, FamilyValidation, ClashWorks buttons and the dockable pane in `RibbonPanelBuilder` and `Application`. Headless worker tasks are not gated.
- Gate API-behavior differences by API presence, not by assumption: `#if REVIT2019`, `#if !REVIT2019`, `#if REVIT2024`, `#if NET5_0_OR_GREATER`. Never guard C# syntax: PolySharp provides it on net4x ([AGENTS.md → PolySharp](AGENTS.md#polysharp)).

## Core rules

- **Inline over indirection.** An options or config `record` used at exactly one call site, with values that never vary, becomes `private static readonly` fields at the point of use (or `private const` for primitives that no branch depends on). Extract a type only when a value is set from outside (UI, caller) or varies across call sites. Named locals that unpack a nested call are not indirection (see [Explaining variables](#explaining-variables)).

## Naming

Follow [Microsoft's naming guidelines](https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/naming-guidelines). For gaps, use the [.NET runtime coding style](https://github.com/dotnet/runtime/blob/master/docs/coding-guidelines/coding-style.md).

- Types, methods and properties: `PascalCase`. Private fields: `_camelCase`. Locals and parameters: `camelCase`. Constants: `PascalCase`, not `ALL_CAPS`. Interfaces: `I` prefix.
- Names are descriptive and self-evident; clarity beats brevity. Allowed: loop counters (`i`, `j`, `k`) and standard abbreviations (`ctx`, `cfg`, `app`, `msg`, `path`, `id`, `dto`, `db`). Never non-standard abbreviations (`prcs`, `hndlr`, `mgr2`).
- Do not repeat the class name in member names. `OrderService._repo` is correct; `OrderService._service` is not.
- If a name needs a comment to be understood, rename it.

## Declarations & modern C#

- File-scoped namespaces (`namespace MyApp;`).
- `var` when the type is obvious from the right-hand side; the explicit type otherwise.
- `string`, `int`, `bool` — not `String`, `Int32`, `Boolean`.
- Fields `readonly` when they never change after construction; classes `sealed` when not designed for inheritance.
- `record` for immutable DTOs and value objects; a plain `class` for mutable state.
- `using` declarations (`using var stream = ...;`) instead of nested `using` blocks.

## Constructors

Prefer a primary constructor for a class that only stores its dependencies. Use `_camelCase` in the signature, so the parameters become captured private fields:

```csharp
// ✓ primary constructor with captured private fields
public sealed class OrderService(ILogger<OrderService> _logger, IOrderRepository _repo) : IOrderService

// ✗ use a primary constructor instead
public sealed class OrderService
{
    private readonly ILogger<OrderService> _logger;
    private readonly IOrderRepository _repo;

    public OrderService(ILogger<OrderService> logger, IOrderRepository repo)
    {
        _logger = logger;
        _repo = repo;
    }
}
```

Use a traditional constructor only when its body does more than assign fields.

## Async & concurrency

- Suffix methods that return `Task` or `ValueTask` with `Async` (exceptions: `Main` and top-level statements).
- **Never `async void`**: its exceptions escape to the `SynchronizationContext` and crash the process. The only exception is a UI event handler with an explicit `try/catch` inside.
- Prefer `ValueTask` on hot paths where the result often completes synchronously.
- `ConfigureAwait(false)` in library and background code.

## Method design

- Keep a method short — preferably up to 50 lines. A guideline, not a hard limit.
- Do not write overloads for optional behaviour; use default values (`bool includeLog = false`). Overload only when parameter types genuinely differ (`string` vs `Stream`).
- Guard clauses: return early instead of nesting.

```csharp
// ✓ guard clauses
public Result Process(Order order)
{
    if (order is null) return Result.Fail("order is null");
    if (!order.IsValid) return Result.Fail("invalid order");

    // main logic here
}

// ✗ deeply nested
public Result Process(Order order)
{
    if (order is not null)
    {
        if (order.IsValid)
        {
            // main logic buried here
        }
    }
}
```

- No dead parameters: every parameter is used, or removed.

### Wrapper methods

A wrapper is a method whose body only forwards — no transformation, validation, logging, exception translation or orchestration: expression-bodied (`=> _inner.X()`) and block-bodied forwarders, a property that only forwards a field, an extension that discards its receiver (`this T _`) — that is really a static call.

```csharp
// ✗ discarded receiver: looks like an extension but is a static call
public static WorkerCommandHandler CreateWorkerHandler(this UIApplication _)
    => AppServices.CreateWorkerHandler();

// ✓ static call at the single call site
var handler = AppServices.CreateWorkerHandler();
```

A wrapper is acceptable only under one external contract:

- **Interface contract.** `ILogger<T>`, `IExternalCommand`, ... require the method. Remove it only with the interface.
- **Cross-version or library-API stability.** A `RevitUtils` helper that stands in for an external API (for example the `RevitExtensions` ports) is kept as a stable surface. A helper the AutoDIM algorithm calls is edited in place, together with its callers ([RevitUtils/AGENTS.md](RevitUtils/AGENTS.md)). Any other `RevitUtils` rename needs `[Obsolete]` and a forwarding shim.
- **Base-class overrides.** `ToString()`, `Equals(object)`, `GetHashCode()`, `Dispose()` are `System.Object` / `IDisposable` contracts, not wrappers.
- **Template method.** A non-virtual base method that calls into subclass-specific state belongs to the subclass as `abstract`, not to a forwarding base.

If none of these applies, the wrapper is a violation. Inline the call.

## Method parameters

### Signature layout

Put all parameters on **one line**. Never wrap a parameter list. The count limits below keep signatures short, so wrapping is not needed.

```csharp
void Export(string path, bool overwrite, Encoding encoding) { } // ✓

void Export(                                                    // ✗
    string path,
    bool overwrite,
    Encoding encoding) { }
```

### Count limits and parameter objects

Apply in order:

1. More than 5 parameters: extract a `record`. Hard limit.
2. More than 3 parameters, and any is a dictionary or a long tuple (3+ elements, or >~80 characters): extract a `record` even when the total is ≤5.
3. Otherwise up to 5 simple parameters inline, on one line.

```csharp
// ✗ 6 parameters
void Process(string path, bool color, int dpi, bool overwrite, string format, bool addBookmarks) { }

// ✓
void Process(string path, ExportOptions options) { }
public record ExportOptions(bool Color, int Dpi, bool Overwrite, string Format, bool AddBookmarks);
```

Prefer `record` for parameter objects.

### DTO instead of sidecar tuples

When a DTO already has a property for auxiliary data, set that property. Do not pass the same data in a parallel tuple or an extra parameter.

```csharp
// ✗ TempFilePath exists on SheetModel but is duplicated in a tuple
List<(SheetModel Sheet, string TempFilePath)> printed = [];

// ✓ populate the DTO in place; pass the DTO only
List<SheetModel> printed = [];
sheet.TempFilePath = tempFile;
printed.Add(sheet);
```

### Argument naming

When an argument's meaning is not obvious at the call site: a repeated literal becomes a named constant; prefer an `enum` over a `bool`; a nested call or non-trivial expression becomes a named local.

```csharp
// ✗ what are these arguments?
DecimalNumber product = CalculateProduct(values, 7, false, null);

// ✓
var options = new ProductOptions { PrecisionDecimals = 7, UseCache = CacheUsage.DontUseCache };
DecimalNumber product = CalculateProduct(values, options, completionDelegate: null);
```

### Explaining variables

Do not pass a complex expression as a method argument, constructor argument or `return` value. Name it first: any calculation (vectors, offsets, arithmetic), a ternary, a long method chain. The name says _what_ the value is; the next line says _what happens to it_.

```csharp
// ✗ calculation inlined into the call or return
func(a + b);
return start - (direction * overhang);

// ✓ named local, then use
XYZ targetPosition = a + b;
func(targetPosition);

XYZ extendedStart = start - (direction * overhang);
XYZ extendedEnd = end + (direction * overhang);
return (extendedStart, extendedEnd);
```

Nested calls have the same problem — inner and outer arguments blend together:

```csharp
// ✗
var result = Process(Normalize(Load(path, encoding), options), filter);

// ✓ each step named; readable left to right
var raw = Load(path, encoding);
var normalized = Normalize(raw, options);
var result = Process(normalized, filter);
```

Keep a nested call only for a trivial accessor (`list.Count`, `item.Id`) when the outer call is obvious at a glance. A named local is not a wrapper method ([Wrapper methods](#wrapper-methods)).

## Iterators, lambdas & tuples

- A deferred `IEnumerable<T>` (`yield return`) is cheaper when consumers may stop early. Never enumerate the same deferred sequence twice — each enumeration runs it again.
- A lambda that is not obvious at a glance (more than one statement) or that is used more than once becomes a named method.
- Use named tuples for multi-value returns; prefer a `record` beyond a trivial pair ([DTO instead of sidecar tuples](#dto-instead-of-sidecar-tuples)).

## Null safety & exceptions

- Nullable reference types are enabled globally in `Directory.Build.props`. Do not add `#nullable enable` per file.
- Do not null-check values the compiler already tracks as non-null, or parameters the composition root always supplies. Redundant checks are noise.
- `ArgumentNullException.ThrowIfNull(param)` at public API boundaries instead of manual `if` checks.
- Null checks belong only at system boundaries: user input, deserialized JSON, external API responses.
- `out` parameters only on `TryGet`-style methods (`bool ok = int.TryParse(value, out var number)`).
- For nullable values use `?.` and `??` / `??=` (`name = text ?? "UserName";`).

## Logging

- Get loggers from `CommonUtils.Logging`: `LoggerFactory.CreateLogger(nameof(MyClass))`, stored in a `private static readonly ILogger _logger` field. Calls use the `Microsoft.Extensions.Logging` API.
- Log only at meaningful boundaries: entry/exit of significant operations, error paths, external I/O, observable state changes.
- Collect loop details in a `StringBuilder` (or `string.Join`), then write **one** log call after the loop. Never log per iteration.

```csharp
_logger.LogInformation("Processed {Count} orders in {ElapsedMs} ms", count, elapsed); // ✓
_logger.LogInformation($"Processed {count} orders");                                    // ✗

// ✓ loop details collected first, then one log
var sb = new StringBuilder();
foreach (var sheet in sheets)
{
    _ = sb.Append(sheet.SheetNumber).Append(", ");
}
_logger.LogInformation("Sheets: {SheetList}", sb.ToString());
```

- Levels: `LogDebug` for trace data, `LogInformation` for progress that matters to operators, `LogWarning` for recoverable problems, `LogError` for failures that need attention. Include the exception when there is one.
- One log per operation, at the highest relevant level. Do not repeat the same event up the call stack.
- Log text is short plain English: what happened, why, and the ids and counts involved. Support reads these logs, not the UI, so they stay in English. UI strings, dialogs and reports stay in Russian. Use the units `mm`, `m2` and `ms`; use `->`, `x`, `<=`, `>=` as separators.

## Error handling

- **Setup code throws. It does not catch.** `try/catch` is for operations whose failure is expected and recoverable: I/O, network, third-party calls. Setup code configures the application or environment — printer drivers, registry, `PrintManager.Apply`, mutex acquisition, logger initialization, composition in `AppServices`, configuration loading. If setup fails, the system is misconfigured; let the exception propagate so the stack trace points at the root cause.
- Convert failures into `ExportResult.Failure(...)` only at the user-facing orchestration boundary, never inside a setup call.
- At most one `try/catch` per method, unless there is a strong reason.
- Catch a specific type (`IOException`, `InvalidOperationException`, ...). A bare `catch (Exception)` without a filter is a violation; to catch almost everything use `when (ex is not OutOfMemoryException and not StackOverflowException)`.
- An empty `catch { }` is forbidden. Every `catch` logs with context, rethrows (`throw;` keeps the stack trace), or returns a meaningful fallback.

```csharp
// ✓
catch (IOException ex)
{
    _logger.LogError(ex, "Failed to write file {Path}", path);
    throw;
}

// ✗
catch { }
```

- Keep messages inside `try` short: operation name and key parameters only (`"SetupPrintSetting failed for {Format} on {Printer}"`).
- Do not silently skip sheets or elements; log enough context to find what was skipped.
- No `Debug.Fail` / `Debug.WriteLine` in production code, except inside `#if DEBUG`.

## Resource management

- Wrap every `IDisposable` in `using` or `using var`, no exceptions: transactions, streams, `HttpClient`, and Revit API objects (`Transaction`, `SubTransaction`, `FailureHandlingOptions`, ...).
- Never write `new HttpClient()` in application code; use one shared instance, otherwise sockets run out under load.
- Release a mutex or semaphore in a `finally` block or with `using`; `ReleaseMutex()` / `Release()` always run in `finally`.
- Paired operations (Open/Close, Acquire/Release) are atomic with respect to exceptions: if the first operation throws, do not run its paired cleanup by hand.

## LINQ & collections

- Method syntax only; no query syntax (`from x in y where ...`).
- Prefer `IEnumerable<T>` for lazy consumption; do not call `.ToList()` without a reason — materialize into the target collection instead.
- `.Any()` over `.Count > 0` (`.Count > 0` only when the type is statically `ICollection<T>`/`List<T>` on a hot path).
- `.FirstOrDefault(predicate)` over `.Where(predicate).FirstOrDefault()`.
- No LINQ inside tight loops or hot paths; materialize once, outside the loop.
- At most three chained operators; beyond that, extract a named variable or method.
- Build strings in loops with `StringBuilder` or `string.Join`; `s += x` allocates per iteration.

## Performance

- No temporary allocations inside tight loops over large collections.
- Cache expensive results within one operation scope.
- `Span<T>` / `Memory<T>` for temporary work on arrays and strings where it applies.
- Profile before you optimize — no blind optimization.
- **Reuse a result you already hold.** If a variable holds the output of a call, pass the variable on; do not call the same factory or getter again in the same flow.

```csharp
// ✗ GetBaseDirectory(path) walks the directory tree twice
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string _, out _);
_ = DirectoryLocator.GetBaseDirectory(path, out string sectionName, out _);

// ✓ sectionName computed once and reused
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string sectionName, out _);
```

## Code quality

- **DRY.** One source of truth. Two identical fragments may stay (KISS); three or more move into a shared method. Signs of a violation: the same `if`/`switch`/validation in two places, constants or format mappings in both code and config.
- **YAGNI.** Build the minimal solution for the current task. No unused flags, parameters or packages. Delete dead code and unused members right away.
- **Explicit over implicit.** Explicit parameters over broad configuration surfaces; direct calls over abstraction chains.
- **Single responsibility.** Each class and method has one job, and the name says exactly what it does.
- **Dependency inversion.** Dependencies arrive through constructors or parameters; no `new` inside a class, no statics. Loggers are the accepted exception ([Logging](#logging)). Composition happens in `AppServices`; there is no DI container.
- A wrapper class that only forwards calls is the same violation as a [wrapper method](#wrapper-methods), with the same exceptions.
- Before you commit: no removable code, no unneeded complexity, no slowdown on large models, no new dependency.

## File & type organization

- One public type per file; the file name matches the type name.
- Prefer a flat folder structure.
- Member order, top to bottom: nested types and events, fields (`const` and `static readonly` first), constructors and finalizers, properties, methods. Within each group sort by accessibility (`public`, `internal`, `protected`, `private`). Group interface implementations together.
- No `#region` blocks — a region big enough to need one belongs in its own class.
- Implicit usings are enabled: do not repeat standard `using` directives; put project-wide namespaces in `GlobalUsings.cs`.

## Revit API

Rules specific to the Revit add-in.

- Never use `async` / `await` inside `Execute` — Revit commands run on the UI thread.
- Never call `Thread.Sleep()` or `SpinWait` on the UI thread; no loops of 5+ seconds without progress logs.
- Never call `get_Geometry(new Options())` on every element — cache the result or pre-filter.
- Never use an unfiltered `FilteredElementCollector`: apply `OfClass`, `OfCategory` or `WherePasses` before materializing.

```csharp
// ✓
var sheets = doc.CollectElements()
    .OfClass<ViewSheet>()
    .WhereElementIsNotElementType()
    .Cast<ViewSheet>();

// ✗
new FilteredElementCollector(doc).Cast<Element>()...
```

- Use one `Transaction` per coherent document change, not one per element.

```csharp
// ✓
using var tx = new Transaction(doc, "Update parameters");
tx.Start();
foreach (var element in elements) element.FindParameter("Mark")?.Set("A");
tx.Commit();

// ✗ one transaction per element
foreach (var element in elements)
{
    using var tx = new Transaction(doc, "Update");
    tx.Start();
    element.FindParameter("Mark")?.Set("A");
    tx.Commit();
}
```

- Do not commit before the main operation finishes if a later failure would leave stray edits.
- Put `[Transaction(TransactionMode)]` and `[Regeneration(RegenerationOption)]` on dispatched commands — Revit reads them by reflection.
- Pass the Revit context (`Document`, `UiDocument`, `ActiveView`, `Selection`) explicitly; no static `Context.UiApplication`.
- Cache expensive Revit data (geometry, parameters, levels) for the length of one command. See [Performance](#performance).
- **Before you write a static helper, a collector or a hand-copied Revit API pattern, check `RevitUtils`** — `RevitExtensions` (collector and lookup extensions), `ViewHelper`, `LinkHelper`, `FamilyHelper`, `UnitManager` and the rest. Reusable Revit API extensions belong in `RevitUtils/Helpers` (`RevitExtensions.cs`). Never copy a Revit API pattern by hand when a helper exists.
- Prefer native Revit API methods over hand-written math: `XYZ.CrossProduct`, `XYZ.DotProduct`, `XYZ.AngleTo`, `Line.Project`, `Curve.Intersect`, `Transform`. They already match Revit's coordinate system and tolerances.
- Use `ExternalEvent` to run transactions and change the document from background threads, modal dialogs or external UI.
- Never call `doc.Delete()` without a backup or explicit user confirmation. Exception: ClashWorks deletes the openings and tasks a merged one takes in without asking (automation needs it); only those it made itself, and the status line lists their IDs.
- `element.FindParameter(name)` / `FindParameter(BuiltInParameter)`, not `LookupParameter` / `get_Parameter`: it reads the instance parameter and falls back to the parameter of the element's type. `id.ToElement<T>(doc)` throws when the element is gone — use it only where the element must exist; `id.ToElementOrDefault(doc)` is the null-safe lookup.
- For native parameters use `BuiltInParameter`, not a name lookup: names depend on the Revit UI language, so the same code can return a different result or `null` under ENG and RUS. A string name is only for shared or project parameters that have no `BuiltInParameter`. Debug runs use the RUS UI ([AGENTS.md → Build](AGENTS.md#build)).

## Tooling

- Enforce the rules with `.editorconfig` and Roslyn analyzers, so the IDE flags violations automatically.
