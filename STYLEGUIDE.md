# Style Guide

## Primary coding rule

**Clear → simple → efficient.** This outranks other style choices when deciding *how* to write code. Do not sacrifice correctness.

1. **Clear** — the solution is obvious at a glance; names and conditions speak for themselves.
2. **Simple** — few branches, helpers, and abstractions.
3. **Efficient** — prefer one pass and local decisions (index / neighbors); do not micro-optimize away clarity.
4. **Best practice** — prefer established programming practices and recommended optimal algorithms when implementing mechanics (stdlib, proven patterns, domain APIs); invent a custom scheme only when those do not fit.

### One pass with conditions beats several passes

When the same outcome can be expressed either as several scans (“find a range → classify → fill”) or as **one loop with `if` / `else if` / `else`**, choose the single pass.

- Prefer **local predicates** on the current item and its neighbors (`idx`, `count`, prev/next) over building an intermediate group, then walking it again.
- Prefer **deciding the result as you go** over collecting indices/flags in pass 1 and applying them in pass 2 or 3.
- Extra passes are justified only when a single pass would be harder to read, wrong, or clearly more expensive — not by default.

A clear single pass beats a clever multi-pass “group then paint” design. Split methods only when the steps are truly distinct. Comments only for non-obvious WHY — never restate an `if`.

```csharp
// ✓ — one pass, decide from idx and neighbors
if (length > width) kind = Long;
else if (idx == 0 && (count == 1 || next.Length > width)) kind = Terminal;
else if (idx == end && prev.Length > width) kind = Terminal;
else kind = Row;

// ✗ — find group end, XOR chain edges, third loop to fill kinds
```

## Programming Priorities

Apply in order; higher wins on conflict:

1. **Clarity & simplicity** — [Primary coding rule](#primary-coding-rule): clear, simple, efficient structure.
2. **Stability** — correctness + predictable behavior on all supported frameworks (`net47`, `net48`, `net8.0-windows`) and Revit versions. Working on all targets beats elegant on one. Test projects are the exception — single `net8.0` TFM, never multi-targeted (see [`AGENTS.md` → Tests](AGENTS.md#tests)).
3. **Performance** — efficient algorithms, no unnecessary allocations — only after 1 and 2 satisfied. Optimize proven hot paths only.

Tie-breaker only — not license to neglect any. Never trade correctness for a shorter algorithm.

## Core Rule

- Follow the [Primary coding rule](#primary-coding-rule) first: readable one-pass logic over clever multi-pass helpers.
- Code as simple as possible while working correctly.
- Prefer simplest solution stable across all targets: `net47`, `net48`, `net8.0-windows`.
- No clever abstractions, unnecessary indirection, framework-specific APIs unless task requires.
- **Prefer inline code over indirection.** Options/config `record` used from exactly one call site with values that never vary → inline as `private static readonly` (or `private const` for primitives with no branch depending on them) fields at point of use instead. Extract to a type only when a value is actually configured externally (DI, UI, caller) or varies across call sites. Named locals that unpack a nested call are not indirection — see [Explaining variables](#explaining-variables).
- Modern C# or .NET API not available on every target → use compatible alternative or guard with conditional compilation.

## Naming

Follows [Microsoft's naming guidelines](https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/naming-guidelines); gaps filled by the [.NET runtime coding style (CodeFX)](https://github.com/dotnet/runtime/blob/master/docs/coding-guidelines/coding-style.md).

- Types, methods, properties: `PascalCase`. Private fields: `_camelCase`. Locals/parameters: `camelCase`. Constants: `PascalCase` (NOT `ALL_CAPS`). Interfaces: `I` prefix.
- Identifiers descriptive and self-evident. Clarity over brevity. Exceptions: loop counters (`i`, `j`, `k`) and industry-standard abbreviations (`ctx`, `cfg`, `app`, `msg`, `path`, `id`, `dto`, `db`).
- NEVER non-standard abbreviations: `prcs`, `expt`, `hndlr`, `mgr2`, `svc2`.
- No repeating class name in member names: `OrderService._service` → wrong; `OrderService._repo` → correct.
- Name needs a comment to be understood → rename it instead.

## Declarations & Modern C#

- **File-scoped namespaces** (`namespace MyApp;`) — reduces nesting.
- `var` when type obvious from RHS; explicit type otherwise.
- Prefer `string`/`int`/`bool` over `String`/`Int32`/`Boolean`.
- `readonly` on fields that never change after construction; `sealed` on classes not designed for inheritance.
- `record` for immutable DTOs and value objects. Standard `class` for EF Core entities or mutable state.
- C# 8+ **`using` declarations** (`using var stream = ...;`) over nested `using` blocks.

## Constructors

PREFER **primary constructor** for classes that only store injected dependencies. Use `_camelCase` directly in the signature to treat as captured private fields:

```csharp
// ✓ — primary constructor with captured private fields
public sealed class OrderService(ILogger<OrderService> _logger, IOrderRepository _repo) : IOrderService

// ✗ — use primary constructor instead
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

Traditional constructor only when the body contains logic beyond field assignment.

## Async & Concurrency

- Suffix methods returning `Task`/`ValueTask` with `Async` (except `Main` or top-level statements).
- **NEVER `async void`.** Exceptions thrown inside it can't be `await`-ed and escape to `SynchronizationContext`, crashing the process. Only exception: UI event handlers with an explicit `try/catch` inside.
- Prefer `ValueTask` over `Task` in hot paths where the result often completes synchronously.
- `ConfigureAwait(false)` in library/background code — avoids `SynchronizationContext` overhead.

## Method Design

- Max ~30 lines per method; above ~80 lines is a strong split signal.
- Single responsibility — method name describes exactly what it does.
- **No overloads for optional behaviour** — one signature with the full parameter set. Use default values (`bool includeLog = false`) instead of overloads differing only by which parameters are exposed. Overloads only when parameter types genuinely differ (e.g. `string` vs `Stream`).

### Wrapper methods

Wrapper method = body is a single forward to another method, with no added logic (no transformation, validation, logging, exception translation, or orchestration). Inline at the call site.

```csharp
// ✗ — pure forward, no value
public CommandContext CreateContext(ExternalCommandData data) => CommandContext.Create(data);

// ✓ — inlined at the (single) call site
var context = CommandContext.Create(commandData);
```

Same anti-pattern in any of these forms: expression-bodied (`=> _inner.X()`), block-bodied (`{ return _inner.X(args); }`), a computed property that just forwards a DTO field, a static property exposing a private static field unchanged, or an extension method whose `this` receiver is discarded (`_`) — a static call dressed as an extension:

```csharp
// ✗ — discarded receiver, smells like extension but is a static call
public static THandler ResolveHandler<THandler>(this ExternalCommandData _)
    where THandler : class, ICommandHandler
    => HandlerRegistry.Resolve<THandler>();

// ✓ — static call at the (single) call site
var handler = HandlerRegistry.Resolve<THandler>();
```

#### Exceptions — when a wrapper is acceptable

Only when satisfying one external contract. MUST carry a `// WHY:` comment in Russian naming the contract — no XML-doc, no remarks.

- **Interface contract** — method exists because an external interface (`ILogger<T>`, `IExternalCommand`, …) requires it. Collapse the wrapper only if the interface is also collapsed.
- **DI seam** — thin adapter from a concrete class to an interface registered in the composition root. Mark `internal sealed` if the seam is private; collapse when the seam is removed.
- **Cross-version stability** — a `RevitUtils` helper that only wraps Nice3point.RevitExtensions. A helper the auto-dimension algorithm calls is edited in place together with its callers (`RevitUtils/AGENTS.md`). Any other RevitUtils rename still needs `[Obsolete]` + a forwarding shim.
- **`override` базового виртуального метода** — `ToString()`, `Equals(object)`, `Dispose()`, `GetHashCode()`. Это контракт `System.Object`/`IDisposable`, не wrapper — не рефакторить «чтобы убрать обёртку».
- **Template-метод в абстрактном базовом классе** — не-`virtual` реализация в `abstract`-базе, использующая `abstract`-свойство наследника. Если наследник переопределяет такой метод, логика специфична — переносите её в наследника, а сам метод помечайте `abstract`.

None of these applies → the wrapper is a violation — inline the call.

- **No dead parameters** — every parameter MUST be used in the method body. Accepted-but-dropped parameters are forbidden — remove or wire through.
- **Guard clauses first:** early return over nested `if`:

```csharp
// ✓ — guard clause
public Result Process(Order order)
{
    if (order is null) return Result.Fail("order is null");
    if (!order.IsValid) return Result.Fail("invalid order");

    // main logic here
}

// ✗ — deeply nested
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

## Method Parameters

Applies to method signatures and primary constructors.

### Signature layout

List all parameters on **one line**. Never break a parameter list across lines.

```csharp
void Export(string path, bool overwrite, Encoding encoding) { } // ✓

void Export(                                                    // ✗
    string path,
    bool overwrite,
    Encoding encoding) { }
```

Count limits below keep signatures short so wrapping isn't needed.

### Count limits & parameter objects

Apply in order:

1. **>5 parameters** → extract into a `record` DTO (or options class). Hard cap.
2. **>3 parameters** and any is a **dictionary** (`Dictionary<,>`, `IReadOnlyDictionary<,>`, `IDictionary<,>`) or a **long tuple** (3+ elements, or longer than ~80 chars on one line) → extract into a `record` DTO, even when total count ≤5.
3. **Otherwise** → up to 5 simple parameters inline on one line.

```csharp
// ✗ — 6 parameters
void Process(string path, bool color, int dpi, bool overwrite, string format, bool addBookmarks) { }

// ✓
void Process(string path, ExportOptions options) { }
public record ExportOptions(bool Color, int Dpi, bool Overwrite, string Format, bool AddBookmarks);

// ✗ — 4 parameters, two heavy (dictionary + 4-tuple element type)
void Merge(IReadOnlyDictionary<ElementId, string> labels, IReadOnlyList<(RoomOffsetLine Line, double Offset, bool IsOuter, string Tag)> lines, double tolerance, ViewPlan view) { }

// ✓
void Merge(MergeContext context) { }
public record MergeContext(IReadOnlyDictionary<ElementId, string> Labels, IReadOnlyList<RoomOffsetLine> Lines, double Tolerance, ViewPlan View);
```

Prefer `record` for parameter objects (see [Declarations & Modern C#](#declarations--modern-c)).

### DTO instead of sidecar tuples

When a DTO already has a property for auxiliary data, **set it on the DTO** — don't pass the same data in a parallel tuple or extra parameter.

```csharp
// ✗ — TempFilePath exists on SheetModel but is duplicated in a tuple
List<(SheetModel Sheet, string TempFilePath)> printed = [];
printed.Add((sheet, tempFile));
// PdfMerger: IReadOnlyList<(SheetModel Sheet, string TempFilePath)>

// ✓ — populate DTO in place; pass the DTO only
List<SheetModel> printed = [];
sheet.TempFilePath = tempFile;
printed.Add(sheet);
// PdfMerger: IReadOnlyList<SheetModel>
```

### Argument naming

When an argument's value isn't self-evident at the call site, apply one of:

- Literal reused identically across multiple call sites → extract a named constant.
- Consider replacing `bool` arguments with an `enum` — clarifies what the values mean.
- Nested calls or a non-trivial expression as an argument → a named local ([Explaining variables](#explaining-variables)).
- Several configuration parameters → group into a class/struct and pass one instance. Benefits: named at the call site, fewer arguments, new parameters don't touch every call site.

```csharp
// ✗ — what are these arguments?
DecimalNumber product = CalculateProduct(values, 7, false, null);

// ✓
var options = new ProductOptions { PrecisionDecimals = 7, UseCache = CacheUsage.DontUseCache };
DecimalNumber product = CalculateProduct(values, options, completionDelegate: null);
```

### Explaining variables

Do not pass a complex expression as a method argument, constructor argument, or `return` value. Name it first, then use the name. The name states *what* the value is; the next line states *what happens to it*.

Extract to a local:
- any calculation — vectors, offsets, coordinates, arithmetic
- a ternary
- a long method chain

Structure every call site: prepare data in named locals, then call (or return).

```csharp
// ✗ — calculation inlined into the call / return
func(a + b);
return start - (direction * overhang);

// ✓ — named local, then use
XYZ targetPosition = a + b;
func(targetPosition);

XYZ extendedStart = start - (direction * overhang);
XYZ extendedEnd = end + (direction * overhang);
return (extendedStart, extendedEnd);
```

Nested calls ("matryoshka") have the same problem: it is unclear where one call's arguments end and the next begin.

```csharp
// ✗ — nested calls; inner and outer arguments blend together
var result = Process(Normalize(Load(path, encoding), options), filter);

// ✓ — each step named; readable left to right
var raw = Load(path, encoding);
var normalized = Normalize(raw, options);
var result = Process(normalized, filter);
```

Keep nested only a trivial accessor (`list.Count`, `item.Id`) when the outer call stays obvious in one glance. A constructor is fine when every argument is already a named local or a trivial accessor — not when an argument is itself a calculation.

This is a local at the call site — not a wrapper method (see [Wrapper methods](#wrapper-methods)).

## Iterators, Lambdas & Tuples

- An iterator (deferred `IEnumerable<T>`, `yield return`) is more efficient when results are consumed lazily — e.g. not all are needed, or consumption can stop early. Materializing immediately via `.ToList()` is less efficient than populating the target collection directly. Avoid enumerating the same iterator more than once — each enumeration re-runs the deferred logic.
- A lambda body that isn't obvious at a glance (more than one statement, ignoring declarations) or reused in more than one place should be a named method instead.
- Prefer named tuples over unnamed ones for multi-value returns — but prefer a `record` or named class over either, especially beyond a trivial pair (see [DTO instead of sidecar tuples](#dto-instead-of-sidecar-tuples)).

## Null Safety & Exceptions

- Nullable reference types enabled globally in `Directory.Build.props` — DO NOT add `#nullable enable` to individual files.
- NEVER null guards for DI-injected parameters (guaranteed non-null by `GetRequiredService`) or for values the compiler/nullable-analysis already tracks as non-null — redundant checks create noise.
- `ArgumentNullException.ThrowIfNull(param)` at public API boundaries instead of manual `if` checks.
- Null checks ONLY at system boundaries: user input, deserialized JSON, external API responses.
- `out` parameters allowed only on `TryGet`-style methods (`bool success = int.TryParse(value, out var number)`).
- Ternary is fine when assigned to a named local. Do not nest a ternary in an argument, constructor, or `return` — see [Explaining variables](#explaining-variables).
- Nullable types: null-conditional operator (`width = element?.Width;`), null-coalescing operators (`name = text ?? "UserName";`, `name ??= "UserName";`).

## Logging

- `Microsoft.Extensions.Logging.ILogger<T>` via constructor injection.
- Log only at meaningful boundaries: entry/exit of significant operations, error paths, external I/O, observable state changes.
- Important details from a loop are fine — accumulate with `StringBuilder` (or `string.Join`), then **one** `Log*` after the loop. Do NOT call `Log*` on every iteration.
- NEVER string interpolation — use named structured placeholders:

```csharp
_logger.LogInformation("Processed {Count} orders in {ElapsedMs} ms", count, elapsed); // ✓
_logger.LogInformation($"Processed {count} orders");                                    // ✗

// ✓ loop details → StringBuilder → one log
var sb = new StringBuilder();
foreach (var sheet in sheets)
{
    _ = sb.Append(sheet.SheetNumber).Append(", ");
}
_logger.LogInformation("Sheets: {SheetList}", sb.ToString());
```

- Levels: `LogDebug` — trace data, internal state. `LogInformation` — observable progress, successful operations that matter to operators. `LogWarning` — recoverable issues, degraded mode. `LogError` — failures requiring attention; always include the exception when available.
- One log per operation at the highest relevant level — do NOT duplicate the same event up the call stack.

## Error Handling

- **Setup code must throw, not catch.** `try/catch` is for operation code (I/O, network, third-party calls whose failure is expected and recoverable) — NOT setup code (anything configuring application, dependencies, or environment: printer drivers, registry, `PrintManager.Apply`, WinSpool, mutex acquire, file logger init, DI composition, config loading). A failed setup call means the system is misconfigured; let the exception propagate so the stack trace points at the root cause. A swallowed setup exception turns a 5-second fix into hours of guessing.
- Convert failures into `ExportResult.Failure(...)` only at the user-facing orchestration boundary, never inside the setup call itself.
- At most one `try/catch` per method unless there's a strong reason.
- Catch a specific type (`IOException`, `InvalidOperationException`, `AbandonedMutexException`, …) — bare `catch (Exception)` without a type filter is a violation. Need to catch almost everything → `when (ex is not OutOfMemoryException and not StackOverflowException)`.
- Empty `catch { }` FORBIDDEN — every `catch` either logs with context, rethrows (`throw;` to preserve the stack trace, or `throw new …(…)` to wrap with a human message), or returns a meaningful fallback:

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

- Log messages inside `try` stay brief — operation name and key parameters only (`"SetupPrintSetting failed for {Format} on {Printer}"`). Stack trace, `InnerException`, environment parameters go in `errorDetails` for debugging, not in every `try`.
- No `Debug.Fail`/`Debug.WriteLine` in production code except under `#if DEBUG` with a `// WHY:` comment.

## Resource Management

- **Все `IDisposable` оборачиваются в `using` или `using var`.** Без исключений: подключения к БД (`SqlConnection`, `DbContext`, `OracleConnection`), транзакции (`DbTransaction`, `SqlTransaction`, любой `ITransaction`), потоки (`Stream`, `StreamReader`, `StreamWriter`, `BinaryReader`, `BinaryWriter`), HTTP (`HttpClient`, `HttpResponseMessage`), любой Revit API-объект с `IDisposable` (`Transaction`, `SubTransaction`, `FailureHandlingOptions`, …). Единственное исключение — объекты, чей жизненный цикл управляется DI-контейнером.
- **`new HttpClient()` в коде приложения запрещён.** Используйте `IHttpClientFactory` или singleton-инстанс — иначе socket exhaustion под нагрузкой.
- **Mutex/Semaphore сбрасываются через `try/finally` или `using`.** `Mutex.ReleaseMutex()`/`Semaphore.Release()` всегда в `finally`.
- **Парные операции (Open/Close, Acquire/Release) атомарны относительно исключений.** Первая операция выбросила исключение → не выполнять парную «очистку» вручную.

## LINQ & Collections

- Method syntax only — no query syntax (`from x in y where ...`).
- Prefer `IEnumerable<T>` over `List<T>` when immediate materialization isn't needed. No `.ToList()` without reason.
- Prefer `.Any()` over `.Count > 0` for general `IEnumerable<T>`; `.Count > 0` only when the type is statically known to be `ICollection<T>`/`List<T>` in hot paths.
- Prefer `.FirstOrDefault(predicate)` over `.Where(predicate).FirstOrDefault()`.
- NEVER LINQ inside tight loops or hot paths — materialize once outside the loop.
- Max 3 chained operators before extracting to a named variable or method.
- `StringBuilder` for string concatenation in loops — `s += x` allocates a new string every iteration (quadratic complexity); use `StringBuilder` or `string.Join`.

## Performance

- No temporary object allocation in tight loops over large collections.
- Cache expensive computations within a single operation scope.
- `Span<T>`/`Memory<T>` for temporary calculations over arrays and strings where applicable.
- Profile before optimizing — no blind optimization.
- **Reuse a result already held — never re-derive via a second call.** A variable already holds a method's output → pass that variable onward; don't call the same factory/getter again later in the same flow.

```csharp
// ✗ — GetBaseDirectory(path) walks the directory tree twice
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string _, out _);
_ = DirectoryLocator.GetBaseDirectory(path, out string sectionName, out _);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),

// ✓ — sectionName computed once, reused
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string sectionName, out _);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),
```

## Code Quality

- **DRY** — one source of truth. Two identical fragments can stay (KISS); three or more → extract into a shared method/class. Signs of violation: same `if`/`switch`/validation in 2+ places; constants or format mappings living both in code and config; two methods in different classes differing only by name.
- **YAGNI** — minimal solution for the current task: no unused flags, parameters, DI registrations, or packages; no dead code — remove unused classes/methods/registrations immediately.
- **Prefer explicit over implicit:** explicit DI registration over auto-scanning; explicit parameters over broad configuration surfaces; direct calls over unnecessary abstraction chains.
- **Single Responsibility** — each class and method has one job.
- **Dependency Inversion** — dependencies via constructor injection, never `new` or statics.
- **Wrapper-класс, который только делегирует вызовы без добавления логики** — то же нарушение, что и [wrapper methods](#wrapper-methods): те же исключения, тот же обязательный `// WHY:`-комментарий над каждым методом.

## Comments

- All explanatory comments, including XML-doc and `// WHY:`, in Russian.
- Concise and clear: one short, unambiguous phrase. No comments explaining WHAT the code does — identifiers cover that. Comments only for WHY: hidden constraints, non-obvious invariants, workarounds for platform/API bugs.
- No `TODO`/`FIXME` in commits — file the task in the issue tracker instead.

### XML-doc comments (`///`)

Only `<summary>` form, only on public APIs:

```csharp
/// <summary>Сохраняет документ по указанному пути с указанными опциями.</summary>
public static bool CreateTransaction(Document doc, string name, Action action, ILogger? logger = null)
```

- Single line, in Russian. Forbidden: `<remarks>`, `<param>`, `<returns>`, `<exception>`, `<example>`, `<typeparam>`, `<value>`, and nested tags (`<see cref>`, `<paramref>`, `<c>`, `<typeparamref>`) — plain text only.
- Signature needs clarification → give it an expressive name instead; duplicating in XML-doc is forbidden.
- No XML-doc on `private`/`internal` members — it's a public API contract, not a place for internal notes.

### Inline comments (`//`)

- Allowed for non-obvious decisions, workarounds for known Revit API bugs, links to external references (issue tracker, RFC).
- Format: `// <short explanation>`. Multi-line block allowed, but every line must carry meaning.
- Don't duplicate an XML-doc comment with an inline comment on the same entity.

### `// WHY:` comments for wrapper methods and classes

When a wrapper method or class is allowed under one of the [wrapper exceptions](#exceptions--when-a-wrapper-is-acceptable), it gets a one-line comment above it:

```csharp
// WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger
public bool IsEnabled(LogLevel logLevel) => log.IsEnabled(logLevel);
```

- Only for wrapper methods covered by an exception — not for methods with real logic.
- Only `// WHY:` — no XML-doc, no `<remarks>`, no `<summary>` duplication.
- Russian, one line, ≤ 80 characters.
- One `// WHY:` per wrapper method — not one for the whole class.

## File & Type Organization

- One public type per file; filename matches the type name.
- Prefer a flat folder structure wherever possible.
- Member order, top to bottom: nested types/events → fields (`const`/`static readonly` first, then instance) → constructors/destructors → properties → methods. Within each group, order by accessibility (`public` → `internal` → `protected` → `private`); group interface implementations together.
- No `#region` blocks — a chunk cohesive enough to wrap in one usually belongs in its own class instead.
- Implicit usings enabled globally — do NOT duplicate standard `using` directives.

## Revit API

Rules specific to Revit add-in development.

- NEVER `async/await` inside `Execute` methods — Revit commands run on the UI thread.
- NEVER `get_Geometry(new Options())` on every element — cache or pre-filter.
- NEVER unfiltered `FilteredElementCollector` — always apply `OfClass`/`OfCategory`/`WherePasses` before materializing:

```csharp
// ✓
var sheets = doc.CollectElements()
    .OfClass<ViewSheet>()
    .WhereElementIsNotElementType()
    .Cast<ViewSheet>();

// ✗
new FilteredElementCollector(doc).Cast<Element>()...
```

- One `Transaction` per coherent document change — NOT per element:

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

- `[Transaction(TransactionMode)]` + `[Regeneration(RegenerationOption)]` on dispatched commands (Revit requires these via reflection).
- Access Revit context via `CommandContext` (`Document`, `UiDocument`, `ActiveView`, `Selection`) — no static `Context.UiApplication`.
- Cache expensive Revit data (geometry, parameters, levels) within a single command execution.
- Use `Nice3point.RevitExtensions` helpers — never duplicate Revit API patterns manually.
- No `doc.Delete()` without backup or explicit user confirmation.
- `element.FindParameter(name)` not `LookupParameter`. `id.ToElement<T>(doc)` not `doc.GetElement(id) as T`.
- **Use `ExternalEvent`** to safely execute transactions and modify the Revit document from background threads, modal dialogs, or external UI.
- **Vector/geometry code: prefer native Revit API methods over hand-rolled math.** Use `XYZ.CrossProduct`, `XYZ.DotProduct`, `XYZ.AngleTo`, `XYZ.Normalize`, `Line.Project`, `Curve.Intersect`, `Transform`, `BoundingBoxXYZ`, etc. instead of reimplementing the same computation — the API versions are already correct for Revit's coordinate system and tolerances.
- **Prefer `BuiltInParameter` over parameter-name lookup for native Revit parameters** — `element.get_Parameter(BuiltInParameter.X)`/`FindParameter(BuiltInParameter.X)`, not `FindParameter("displayed name")`. A name lookup resolves against Revit's current UI language, so identical code can silently return a different result (or `null`) between an ENG and RUS session — invisible in normal testing, surfaces only when someone runs Revit in a different UI language. Reserve string-name lookup for shared/project parameters with no `BuiltInParameter` equivalent.

## Tooling & Organization

- Enforce rules via `.editorconfig` and Roslyn Analyzers (e.g., `SonarAnalyzer.CSharp`, `Meziantou.Analyzer`) — the IDE catches violations automatically.
- Use `GlobalUsings.cs` for project-wide common namespaces — keeps individual files clean.
