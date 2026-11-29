# Style Guide

## Priorities

Apply in order. A higher rule wins on conflict. The order only settles conflicts; it does not make any rule optional.

1. **Clear** — the solution is obvious at a glance. Names and conditions explain themselves.
2. **Simple** — few branches, helpers and abstractions.
3. **Stable** — correct and predictable on all supported targets (`net47`, `net48`, `net8.0-windows`) and Revit versions. Working on all targets beats elegant on one. Test projects are the exception: `net8.0` only ([AGENTS.md → Tests](AGENTS.md#tests)).
4. **Efficient** — one pass, local decisions, no unnecessary allocations. Optimize proven hot paths only.

Never trade correctness for a shorter algorithm. Use established practices first: the standard library, proven patterns and domain APIs. Invent a custom scheme only when they do not fit.

### One pass beats several passes

When one loop with `if` / `else if` / `else` can produce the result, use one loop. Prefer:

- local predicates on the current item and its neighbours (`idx`, `count`, previous and next items);
- deciding the result as you go, not collecting flags in pass 1 and applying them in passes 2 and 3.

Use an extra pass only when one pass would be harder to read, wrong, or clearly more expensive.

```csharp
// ✓ one pass, decided from idx and neighbours
if (length > width) kind = Long;
else if (idx == 0 && (count == 1 || next.Length > width)) kind = Terminal;
else if (idx == end && prev.Length > width) kind = Terminal;
else kind = Row;

// ✗ find group end, XOR chain edges, third loop to fill kinds
```

Split a method only when its steps are truly distinct.

## Core rules

- **Inline over indirection.** An options or config `record` used at exactly one call site, with values that never vary, becomes `private static readonly` fields at the point of use (or `private const` for primitives that no branch depends on). Extract a type only when a value is set from outside (UI, caller) or varies across call sites. Named locals that unpack a nested call are not indirection (see [Explaining variables](#explaining-variables)).
- **Guard target-specific framework APIs** with `#if` (for example `NET5_0_OR_GREATER`), or use APIs that exist on all targets. Never guard C# syntax: PolySharp provides it on net4x ([AGENTS.md → PolySharp](AGENTS.md#polysharp)).

## Naming

Follow [Microsoft's naming guidelines](https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/naming-guidelines). For gaps, use the [.NET runtime coding style](https://github.com/dotnet/runtime/blob/master/docs/coding-guidelines/coding-style.md).

- Types, methods and properties: `PascalCase`. Private fields: `_camelCase`. Locals and parameters: `camelCase`. Constants: `PascalCase`, not `ALL_CAPS`. Interfaces: `I` prefix.
- Names are descriptive and self-evident. Clarity beats brevity. Exceptions: loop counters (`i`, `j`, `k`) and standard abbreviations (`ctx`, `cfg`, `app`, `msg`, `path`, `id`, `dto`, `db`).
- Never use non-standard abbreviations such as `prcs`, `expt`, `hndlr`, `mgr2` or `svc2`.
- Do not repeat the class name in member names. `OrderService._repo` is correct; `OrderService._service` is not.
- If a name needs a comment to be understood, rename it.

## Declarations & modern C#

- Use file-scoped namespaces (`namespace MyApp;`).
- Use `var` when the type is obvious from the right-hand side. Write the explicit type otherwise.
- Use `string`, `int` and `bool`, not `String`, `Int32` and `Boolean`.
- Mark fields `readonly` when they never change after construction. Mark classes `sealed` when they are not designed for inheritance.
- Use `record` for immutable DTOs and value objects. Use a plain `class` for EF Core entities or mutable state.
- Use `using` declarations (`using var stream = ...;`) instead of nested `using` blocks.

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

- Suffix methods that return `Task` or `ValueTask` with `Async`. Exceptions: `Main` and top-level statements.
- **Never `async void`.** Its exceptions cannot be awaited. They escape to the `SynchronizationContext` and crash the process. The only exception is a UI event handler with an explicit `try/catch` inside.
- Prefer `ValueTask` on hot paths where the result often completes synchronously.
- Use `ConfigureAwait(false)` in library and background code.

## Method design

- Keep a method short: preferably up to 50 lines. This is a guideline, not a hard limit.
- Do not write overloads for optional behaviour. Use one signature with default values (`bool includeLog = false`). Overload only when parameter types genuinely differ, for example `string` and `Stream`.
- Use guard clauses: return early instead of nesting.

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

- No dead parameters. Every parameter must be used. Remove it or pass it through.

### Wrapper methods

A wrapper is a method whose body only forwards to another method, with no transformation, validation, logging, exception translation or orchestration. Inline it at the call site. This includes:

- expression-bodied (`=> _inner.X()`) and block-bodied forwarders;
- a computed property that only forwards a DTO field;
- a static property that exposes a private static field unchanged;
- an extension method that discards its receiver (`this T _`). It is really a static call.

```csharp
// ✗ discarded receiver: looks like an extension but is a static call
public static THandler ResolveHandler<THandler>(this ExternalCommandData _)
    where THandler : class, ICommandHandler
    => HandlerRegistry.Resolve<THandler>();

// ✓ static call at the single call site
var handler = HandlerRegistry.Resolve<THandler>();
```

A wrapper is acceptable only when it satisfies one external contract:

- **Interface contract.** An interface (`ILogger<T>`, `IExternalCommand`, ...) requires the method. Remove the wrapper only if the interface goes too.
- **Cross-version stability.** A `RevitUtils` helper that only wraps Nice3point.RevitExtensions. A helper that the AutoDIM algorithm calls is edited in place, together with its callers ([RevitUtils/AGENTS.md](RevitUtils/AGENTS.md)). Any other `RevitUtils` rename needs `[Obsolete]` and a forwarding shim.
- **Base-class overrides.** `ToString()`, `Equals(object)`, `Dispose()` and `GetHashCode()` are `System.Object` and `IDisposable` contracts, not wrappers. Do not refactor them just to remove the "wrapper".
- **Template method.** A non-virtual method in an abstract base class that calls an abstract property of the subclass. If a subclass overrides such a method, its logic is subclass-specific. Move that logic to the subclass and mark the base method `abstract`.

If none of these applies, the wrapper is a violation. Inline the call.

## Method parameters

### Signature layout

Put all parameters on **one line**. Never wrap a parameter list.

```csharp
void Export(string path, bool overwrite, Encoding encoding) { } // ✓

void Export(                                                    // ✗
    string path,
    bool overwrite,
    Encoding encoding) { }
```

The count limits below keep signatures short, so wrapping is not needed.

### Count limits and parameter objects

Apply these rules in order:

1. More than 5 parameters: extract a `record` (or an options class). This is a hard limit.
2. More than 3 parameters, and any of them is a dictionary (`Dictionary<,>`, `IReadOnlyDictionary<,>`, `IDictionary<,>`) or a long tuple (3+ elements, or longer than about 80 characters on one line): extract a `record`, even when the total is 5 or fewer.
3. Otherwise: up to 5 simple parameters inline, on one line.

```csharp
// ✗ 6 parameters
void Process(string path, bool color, int dpi, bool overwrite, string format, bool addBookmarks) { }

// ✓
void Process(string path, ExportOptions options) { }
public record ExportOptions(bool Color, int Dpi, bool Overwrite, string Format, bool AddBookmarks);

// ✗ 4 parameters, two of them heavy (dictionary and a 4-tuple element type)
void Merge(IReadOnlyDictionary<ElementId, string> labels, IReadOnlyList<(RoomOffsetLine Line, double Offset, bool IsOuter, string Tag)> lines, double tolerance, ViewPlan view) { }

// ✓
void Merge(MergeContext context) { }
public record MergeContext(IReadOnlyDictionary<ElementId, string> Labels, IReadOnlyList<RoomOffsetLine> Lines, double Tolerance, ViewPlan View);
```

Prefer `record` for parameter objects.

### DTO instead of sidecar tuples

When a DTO already has a property for auxiliary data, set that property. Do not pass the same data in a parallel tuple or an extra parameter.

```csharp
// ✗ TempFilePath exists on SheetModel but is duplicated in a tuple
List<(SheetModel Sheet, string TempFilePath)> printed = [];
printed.Add((sheet, tempFile));
// PdfMerger: IReadOnlyList<(SheetModel Sheet, string TempFilePath)>

// ✓ populate the DTO in place; pass the DTO only
List<SheetModel> printed = [];
sheet.TempFilePath = tempFile;
printed.Add(sheet);
// PdfMerger: IReadOnlyList<SheetModel>
```

### Argument naming

When an argument's meaning is not obvious at the call site:

- A literal used the same way at several call sites becomes a named constant.
- Consider an `enum` instead of a `bool` argument.
- A nested call or a non-trivial expression becomes a named local ([Explaining variables](#explaining-variables)).

```csharp
// ✗ what are these arguments?
DecimalNumber product = CalculateProduct(values, 7, false, null);

// ✓
var options = new ProductOptions { PrecisionDecimals = 7, UseCache = CacheUsage.DontUseCache };
DecimalNumber product = CalculateProduct(values, options, completionDelegate: null);
```

### Explaining variables

Do not pass a complex expression as a method argument, constructor argument or `return` value. Name it first, then use the name. The name says _what_ the value is. The next line says _what happens to it_. Extract to a local:

- any calculation (vectors, offsets, coordinates, arithmetic);
- a ternary;
- a long method chain.

Prepare the data in named locals, then call or return.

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

Nested calls have the same problem: it is unclear where one call's arguments end and the next begin.

```csharp
// ✗ nested calls; inner and outer arguments blend together
var result = Process(Normalize(Load(path, encoding), options), filter);

// ✓ each step named; readable left to right
var raw = Load(path, encoding);
var normalized = Normalize(raw, options);
var result = Process(normalized, filter);
```

Keep a nested call only for a trivial accessor (`list.Count`, `item.Id`) when the outer call is obvious at a glance. A constructor call is fine when every argument is already a named local or a trivial accessor. A named local is not a wrapper method ([Wrapper methods](#wrapper-methods)).

## Iterators, lambdas & tuples

- A deferred `IEnumerable<T>` (`yield return`) is cheaper when consumers may stop early. Do not enumerate the same deferred sequence twice. Each enumeration runs it again.
- A lambda that is not obvious at a glance (more than one statement, ignoring declarations) or that is used in more than one place becomes a named method.
- Use named tuples for multi-value returns. Prefer a `record` or a named class for anything beyond a trivial pair ([DTO instead of sidecar tuples](#dto-instead-of-sidecar-tuples)).

## Null safety & exceptions

- Nullable reference types are enabled globally in `Directory.Build.props`. Do not add `#nullable enable` to individual files.
- Do not null-check values that the compiler already tracks as non-null, or constructor parameters that the composition root always supplies. Redundant checks are noise.
- Use `ArgumentNullException.ThrowIfNull(param)` at public API boundaries instead of manual `if` checks.
- Null checks belong only at system boundaries: user input, deserialized JSON and external API responses.
- Use `out` parameters only on `TryGet`-style methods (`bool success = int.TryParse(value, out var number)`).
- For nullable values, use the null-conditional operator (`width = element?.Width;`) and the null-coalescing operators (`name = text ?? "UserName";`, `name ??= "UserName";`).

## Logging

- Get loggers from `CommonUtils.Logging`: `LoggerFactory.CreateLogger(nameof(MyClass))`, stored in a `private static readonly ILogger _logger` field. Logger calls use the `Microsoft.Extensions.Logging` API.
- Log only at meaningful boundaries: entry and exit of significant operations, error paths, external I/O, and observable state changes.
- Collect details from a loop in a `StringBuilder` (or with `string.Join`), then write **one** log call after the loop. Never log on every iteration.
- Use named placeholders. Never use string interpolation.

```csharp
_logger.LogInformation("Processed {Count} orders in {ElapsedMs} ms", count, elapsed); // ✓
_logger.LogInformation($"Processed {count} orders");                                    // ✗

// ✓ loop details collected in a StringBuilder, then one log
var sb = new StringBuilder();
foreach (var sheet in sheets)
{
    _ = sb.Append(sheet.SheetNumber).Append(", ");
}
_logger.LogInformation("Sheets: {SheetList}", sb.ToString());
```

- Levels: `LogDebug` for trace data and internal state. `LogInformation` for observable progress and successful operations that matter to operators. `LogWarning` for recoverable problems and degraded mode. `LogError` for failures that need attention. Include the exception when there is one.
- Write one log per operation, at the highest relevant level. Do not repeat the same event up the call stack.
- Log text is short plain English: what happened, why, and the ids and counts involved. Support reads these logs, not the UI, so they stay in English. UI strings, dialogs and reports stay in Russian. Use the units `mm`, `m2` and `ms`. Use `->`, `x`, `<=` and `>=` as separators. Do not write long duplicated Russian diagnostics in log paths.

## Error handling

- **Setup code throws. It does not catch.** `try/catch` is for operations whose failure is expected and recoverable, such as I/O, network and third-party calls. Setup code configures the application, its dependencies or its environment. Examples: printer drivers, the registry, `PrintManager.Apply`, WinSpool, mutex acquisition, file logger initialization, composition in `AppServices`, and configuration loading. If setup fails, the system is misconfigured. Let the exception propagate so the stack trace points at the root cause. A swallowed setup exception turns a five-second fix into hours of guessing.
- Convert failures into `ExportResult.Failure(...)` only at the user-facing orchestration boundary, never inside a setup call.
- Use at most one `try/catch` per method, unless there is a strong reason.
- Catch a specific type (`IOException`, `InvalidOperationException`, `AbandonedMutexException`, ...). A bare `catch (Exception)` without a filter is a violation. To catch almost everything, use `when (ex is not OutOfMemoryException and not StackOverflowException)`.
- An empty `catch { }` is forbidden. Every `catch` must log with context, rethrow (`throw;` keeps the stack trace; `throw new ...(...)` wraps the error with a clear message), or return a meaningful fallback.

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

- Keep log messages inside `try` short: the operation name and key parameters only, for example `"SetupPrintSetting failed for {Format} on {Printer}"`. Put stack traces, `InnerException` and environment details into `errorDetails` for debugging, not into every `try`.
- Do not silently skip sheets or elements. Log enough context to find what was skipped.
- No `Debug.Fail` or `Debug.WriteLine` in production code, except inside `#if DEBUG`.

## Resource management

- Wrap every `IDisposable` in `using` or `using var`, with no exceptions. This includes database connections, transactions, streams, `HttpClient` and `HttpResponseMessage`, and Revit API objects that implement `IDisposable` (`Transaction`, `SubTransaction`, `FailureHandlingOptions`, ...).- Never write `new HttpClient()` in application code. Use one shared instance. Otherwise sockets run out under load.
- Release a mutex or semaphore in a `finally` block or with `using`. `ReleaseMutex()` and `Release()` always run in `finally`.
- Paired operations (Open/Close, Acquire/Release) are atomic with respect to exceptions. If the first operation throws, do not run its paired cleanup by hand.

## LINQ & collections

- Use method syntax only. Do not use query syntax (`from x in y where ...`).
- Prefer `IEnumerable<T>` when results are consumed lazily. Do not call `.ToList()` without a reason. Materialize directly into the target collection instead.
- Prefer `.Any()` over `.Count > 0`. Use `.Count > 0` only when the type is statically `ICollection<T>` or `List<T>` on a hot path.
- Prefer `.FirstOrDefault(predicate)` over `.Where(predicate).FirstOrDefault()`.
- Never use LINQ inside tight loops or hot paths. Materialize once, outside the loop.
- Use at most three chained operators. Beyond that, extract a named variable or method.
- Use `StringBuilder` or `string.Join` to build strings in loops. `s += x` allocates a new string on every iteration.

## Performance

- Do not allocate temporary objects inside tight loops over large collections.
- Cache expensive results within one operation scope.
- Use `Span<T>` or `Memory<T>` for temporary work on arrays and strings where it applies.
- Profile before you optimize. No blind optimization.
- **Reuse a result you already hold.** If a variable holds the output of a call, pass the variable on. Do not call the same factory or getter again in the same flow.

```csharp
// ✗ GetBaseDirectory(path) walks the directory tree twice
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string _, out _);
_ = DirectoryLocator.GetBaseDirectory(path, out string sectionName, out _);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),

// ✓ sectionName computed once and reused
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string sectionName, out _);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),
```

## Code quality

- **DRY.** Keep one source of truth. Two identical fragments may stay (KISS). Three or more move into a shared method or class. Signs of a violation: the same `if`, `switch` or validation in two or more places; constants or format mappings in both code and config; two methods in different classes that differ only by name.
- **YAGNI.** Build the minimal solution for the current task. No unused flags, parameters or packages. Delete dead code and unused members right away.
- **Explicit over implicit.** Use explicit parameters instead of broad configuration surfaces. Use direct calls instead of unnecessary abstraction chains.
- **Single responsibility.** Each class and method has one job. The method name says exactly what the method does.
- **Dependency inversion.** Pass dependencies through constructors or parameters. Do not create them with `new` inside a class, and do not reach for statics. Loggers are the accepted exception ([Logging](#logging)). Composition happens in `AppServices`; there is no DI container.
- A wrapper class that only forwards calls is the same violation as a [wrapper method](#wrapper-methods), with the same exceptions.
- Before you commit, check that the change adds no code that can be removed, no unneeded complexity, no slowdown on large models, and no new dependency.

## File & type organization

- One public type per file. The file name matches the type name.
- Prefer a flat folder structure.
- Member order, top to bottom: nested types and events, then fields (`const` and `static readonly` first, then instance fields), then constructors and finalizers, then properties, then methods. Within each group, sort by accessibility (`public`, `internal`, `protected`, `private`). Group interface implementations together.
- Do not use `#region` blocks. A region big enough to need one usually belongs in its own class.
- Implicit usings are enabled. Do not repeat standard `using` directives. Put project-wide namespaces in `GlobalUsings.cs`.

## Revit API

Rules specific to the Revit add-in.

- Never use `async` / `await` inside `Execute`. Revit commands run on the UI thread.
- Never call `Thread.Sleep()` or `SpinWait` on the UI thread. Do not run loops for 5 seconds or more without progress logs.
- Never call `get_Geometry(new Options())` on every element. Cache the result or pre-filter the elements.
- Never use an unfiltered `FilteredElementCollector`. Apply `OfClass`, `OfCategory` or `WherePasses` before you materialize the result.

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

// ✗
foreach (var element in elements)
{
    using var tx = new Transaction(doc, "Update");
    tx.Start();
    element.FindParameter("Mark")?.Set("A");
    tx.Commit();
}
```

- Do not commit a transaction before the main operation finishes if a later failure would leave stray edits.
- Put `[Transaction(TransactionMode)]` and `[Regeneration(RegenerationOption)]` on dispatched commands. Revit reads them by reflection.
- Pass the Revit context (`Document`, `UiDocument`, `ActiveView`, `Selection`) in explicitly. Do not use a static `Context.UiApplication`.
- Cache expensive Revit data (geometry, parameters, levels) for the length of one command. See [Performance](#performance).
- Use the `Nice3point.RevitExtensions` helpers. Never copy a Revit API pattern by hand.
- Use native Revit API methods instead of hand-written math: `XYZ.CrossProduct`, `XYZ.DotProduct`, `XYZ.AngleTo`, `XYZ.Normalize`, `Line.Project`, `Curve.Intersect`, `Transform`, `BoundingBoxXYZ`, and so on. They already match Revit's coordinate system and tolerances.
- Use `ExternalEvent` to run transactions and change the document from background threads, modal dialogs or external UI.
- Never call `doc.Delete()` without a backup or explicit user confirmation.
- Use `element.FindParameter(name)`, not `LookupParameter`. Use `id.ToElement<T>(doc)`, not `doc.GetElement(id) as T`.
- For native Revit parameters, use `BuiltInParameter`, not a name lookup. A name lookup depends on the Revit UI language, so the same code can return a different result or `null` under ENG and RUS. Use a string name only for shared or project parameters that have no `BuiltInParameter`. Debug runs use the RUS UI ([AGENTS.md → Build](AGENTS.md#build)).

## Tooling

- Enforce rules with `.editorconfig` and Roslyn analyzers. The IDE then flags violations automatically.
