# Style Guide

## Programming Priorities

Apply in order; higher wins on conflict:

1. **Stability** — correctness + predictable behavior on all supported frameworks (`net47`, `net48`, `net8.0-windows`) and Revit versions. Working on all targets beats elegant on one.
2. **Simplicity** — minimum code for maximum functionality. No speculative abstractions, no boilerplate for hypothetical needs. Simpler cross-framework solution beats clever modern API.
3. **Performance** — efficient algorithms, no unnecessary allocations — only after 1 and 2 satisfied. Optimize proven hot paths only.

Tie-breaker only — not license to neglect any.

## Core Rule

- Code as simple as possible while working correctly.
- Prefer simplest solution stable across all targets: `net47`, `net48`, `net8.0-windows`.
- No clever abstractions, unnecessary indirection, framework-specific APIs unless task requires.
- **Prefer inline code over indirection.** Options/config `record` used from exactly one call site with values that never vary → inline as `private static readonly` (or `private const` for primitives with no branch depending on them) fields at point of use instead. Extract to a type only when a value is actually configured externally (DI, UI, caller) or varies across call sites.
- Modern C# or .NET API not available on every target → use compatible alternative or guard with conditional compilation.
- Stability across all supported Revit versions beats stylistic elegance.

## Naming

Naming conventions follow [Microsoft's naming guidelines](https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/naming-guidelines). For cases Microsoft's guidelines don't cover, follow the [.NET runtime coding style (CodeFX)](https://github.com/dotnet/runtime/blob/master/docs/coding-guidelines/coding-style.md).

- Types, methods, properties: `PascalCase`.
- Private fields: `_camelCase`.
- Local variables, parameters: `camelCase`.
- Constants: `PascalCase` (NOT `ALL_CAPS`).
- Interfaces: `I` prefix — `IExportProcessor`, `IRepository`.
- Identifiers descriptive and self-evident. Clarity over brevity. Exceptions: loop counters (`i`, `j`, `k`) and industry-standard abbreviations (`ctx`, `cfg`, `app`, `msg`, `path`, `id`, `dto`, `db`).
- NEVER non-standard abbreviations: `prcs`, `expt`, `hndlr`, `mgr2`, `svc2` — forbidden.
- No repeating class name in member names: `OrderService._service` → wrong; `OrderService._repo` → correct.
- Names self-evident — name needs comment → rename it.

## Declarations & Modern C#

- **File-scoped namespaces** (`namespace MyApp;`) — reduces nesting.
- `var` when type obvious from RHS; explicit type otherwise.
- Prefer `string`/`int`/`bool` over `String`/`Int32`/`Boolean`.
- `readonly` on fields that never change after construction.
- `sealed` on classes not designed for inheritance.
- `record` for immutable DTOs and value objects. Standard `class` for EF Core entities or mutable state.
- C# 8+ **`using` declarations** (`using var stream = ...;`) over nested `using` blocks — reduces vertical nesting.

## Constructors

- PREFER **primary constructor** for classes that only store injected dependencies. Use `_camelCase` directly in signature to treat as captured private fields:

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

- Traditional constructor only when body contains logic beyond field assignment.

## Async & Concurrency

- Suffix methods returning `Task` or `ValueTask` with `Async` (except `Main` or top-level statements).
- NEVER `async void` (except UI event handlers).
- Prefer `ValueTask` over `Task` in hot paths where result often completes synchronously.
- `ConfigureAwait(false)` in library/background code — avoids `SynchronizationContext` overhead.

## Method Design

- Max ~30 lines per method; above ~80 lines strong split signal.
- Single responsibility — method name describes exactly what it does.
- **No overloads for optional behaviour** — one signature with full parameter set. Use default values (`bool includeLog = false`) instead of overloads differing only by which parameters exposed or forwarded. Overloads only when parameter types genuinely differ (e.g. `string` vs `Stream`).

### Wrapper methods

Wrapper method = body is single forward to another method, no added logic (no transformation, no validation, no logging, no exception translation, no orchestration). Inline at call site.

```csharp
// ✗ — pure forward, no value
public CommandContext CreateContext(ExternalCommandData data) => CommandContext.Create(data);

// ✓ — inlined at the (single) call site
var context = CommandContext.Create(commandData);
```

Rule covers all forms — same anti-pattern:

- Expression-bodied method: `public X Method() => _inner.X();` or `public X Method(args) => Other.Method(args);` where all arguments forwarded verbatim.
- Block-bodied method: `{ return _inner.X(args); }` or `{ _inner.X(); }`.
- Computed property on record/DTO: `public bool HasFailures => Errors.HasErrors;` when call site already has `Errors`.
- Static property exposing private static field with no transformation: `public static IReadOnlyList<T> All => _items;` over `private static readonly` field of same type.
- Extension method whose `this` receiver is discarded (`_`). Discarded receiver = static call dressed as extension. Drop `this`, drop `_`, call static method directly.

```csharp
// ✗ — discarded receiver, smells like extension but is a static call
public static THandler ResolveHandler<THandler>(this ExternalCommandData _)
    where THandler : class, ICommandHandler
    => HandlerRegistry.Resolve<THandler>();

// ✓ — static call at the (single) call site
var handler = HandlerRegistry.Resolve<THandler>();
```

#### Exceptions — when wrapper acceptable

Wrapper acceptable only when satisfying one external contract. MUST carry `// WHY:` comment in Russian naming the contract; no XML-doc, no remarks.

- **Interface contract** — method exists because external interface (`ILogger<T>`, `IExternalCommand`, …) requires it. Collapse wrapper only if interface also collapsed.
- **DI seam** — thin adapter from concrete class to interface registered in composition root. Mark `internal sealed` if seam is private; collapse when seam removed.
- **Cross-version stability** — `RevitUtils` helper exposing Nice3point.RevitExtensions API on every supported Revit version. Per `RevitUtils/AGENTS.md`, cannot delete or rename without `[Obsolete]` + forwarding shim — thin pass-through is correct maintenance state until shim consumed.
- **`override` базового виртуального метода** — `ToString()`, `Equals(object)`, `Dispose()`, `GetHashCode()` и т.п. Это контракт `System.Object` / `IDisposable`, не wrapper. Не рефакторить «чтобы убрать обёртку».
- **Template-метод в абстрактном базовом классе** — не-`virtual` реализация в `abstract`-базе, использующая `abstract`-свойство наследника. Наследник не должен переопределять такой метод: если переопределяет, значит логика специфична — переносите её в наследника и помечайте метод `abstract`. Пример: `SheetProcessorBase.Execute` живёт в базе, а `ExportCore` — `abstract`, потому что зависит от формата экспорта.

None of four exceptions applies → wrapper is violation — inline the call.

- **No dead parameters** — every parameter MUST be used inside method body. Accepted-but-dropped parameters (never read, never forwarded) FORBIDDEN — remove or wire through.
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

- List all parameters on **one line** (horizontal). Never break a parameter list across lines.

```csharp
void Export(string path, bool overwrite, Encoding encoding) { }                       // ✓
void Export(string path, bool overwrite, Encoding encoding, ExportOptions options) { } // ✓

void Export(                                                                          // ✗
    string path,
    bool overwrite,
    Encoding encoding) { }
```

Count limits below keep signatures short; wrapping should not be needed.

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

When a DTO already has a property for auxiliary data, **set it on the DTO** — do not pass the same data in a parallel tuple or extra parameter.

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

Downstream code reads `sheet.TempFilePath` directly — no tuple unpacking.

### Argument naming

When an argument's value isn't self-evident at the call site, apply one of:

- Argument is a literal reused identically across multiple call sites → extract a named constant, making the constraint explicit and enforced.
- Consider replacing `bool` arguments with an `enum` argument — clarifies what the values mean.
- Replace large, complex nested expressions with named variables.
- For methods with several configuration parameters, group them into a class or struct and pass a single instance instead. Benefits: parameters are named at the call site (clarifies intent), fewer method arguments (easier to read and write the call), and new parameters can be added without touching every call site.

```csharp
// ✗ — what are these arguments?
DecimalNumber product = CalculateProduct(values, 7, false, null);

// ✓
var options = new ProductOptions
{
    PrecisionDecimals = 7,
    UseCache = CacheUsage.DontUseCache,
};
DecimalNumber product = CalculateProduct(values, options, completionDelegate: null);
```

## Iterators, Lambdas & Tuples

### Iterators vs. materialized collections

Pick whichever fits the consumption pattern:

- An iterator (deferred `IEnumerable<T>`, `yield return`) is more efficient when results are consumed lazily — e.g. not all of them are needed, or consumption can stop early.
- Materializing an iterator immediately via `.ToList()` is less efficient than populating the target collection directly.
- Avoid enumerating the same iterator more than once — each enumeration re-runs the deferred logic.

### Lambdas vs. named methods

A lambda body that isn't obvious at a glance (more than one statement, ignoring declarations) or that's reused in more than one place should be a named method instead.

### Tuples as return values

Prefer named tuples over unnamed ones when returning multiple values — but prefer a `record` or named class over either, especially for anything beyond a trivial pair (see [DTO instead of sidecar tuples](#dto-instead-of-sidecar-tuples) above).

## Null Safety & Exceptions

- Nullable reference types enabled globally in `Directory.Build.props` — DO NOT add `#nullable enable` to individual files.
- NEVER null guards for DI-injected parameters — guaranteed non-null by `GetRequiredService`.
- NEVER null guards for values compiler/nullable-analysis already tracks as non-null.
- `ArgumentNullException.ThrowIfNull(param)` for public API boundaries instead of manual `if` checks.
- Null checks ONLY at system boundaries: user input, deserialized JSON, external API responses.
- `out` parameters allowed only on `TryGet`-style methods (`bool success = int.TryParse(value, out var number)`).
- Prefer the ternary operator when it's available and improves readability.
- Add null checks for nullable types via:
  - Null-conditional operator: `width = element?.Width;`
  - Null-coalescing operators: `name = text ?? "UserName";` and `name ??= "UserName";`

## Logging

- `Microsoft.Extensions.Logging.ILogger<T>` via constructor injection.
- Log only at meaningful boundaries: entry/exit of significant operations, error paths, external I/O, observable state changes.
- NEVER log inside tight loops — one summary log after the loop.
- NEVER string interpolation — use named structured placeholders:

```csharp
_logger.LogInformation("Processed {Count} orders in {ElapsedMs} ms", count, elapsed); // ✓
_logger.LogInformation($"Processed {count} orders");                                    // ✗
```

- Level rules:
  - `LogDebug` — trace data, internal state, values useful only during debugging.
  - `LogInformation` — observable progress, successful operations that matter to operators.
  - `LogWarning` — recoverable issues, degraded mode, unexpected but non-fatal state.
  - `LogError` — failures requiring attention; always include exception when available.
- One log per operation at highest relevant level — do NOT duplicate same event up call stack.

## Error Handling

- **Setup code must throw, not catch.** `try/catch` for operation code (I/O, network, third-party calls whose failure expected and recoverable). NOT for setup code — any call configuring application, dependencies, or environment. Setup call fails → system misconfigured; let exception propagate so stack trace points at root cause during debug. Swallowed setup exception turns 5-second fix into hours of guessing. Applies to printer drivers, registry, `PrintManager.Apply`, WinSpool, mutex acquire, file logger init, DI composition, config loading, any other third-party API initialization.
- `try/catch` only around external/unpredictable code: external APIs, file I/O, third-party libraries. Convert failures into `ExportResult.Failure(...)` only at user-facing orchestration boundary, never inside setup call itself.
- At most one `try/catch` per method unless strong reason.
- Empty `catch { }` FORBIDDEN — always log with context or rethrow:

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

- No `Debug.Fail` / `Debug.WriteLine` in production code except under `#if DEBUG` with WHY comment.
- **`catch (Exception)` без type-фильтра — нарушение.** Ловите конкретный тип (`IOException`, `InvalidOperationException`, `AbandonedMutexException`, …). Нужно поймать «почти всё» — используйте `when (ex is not OutOfMemoryException and not StackOverflowException)`. Голый `catch (Exception)` скрывает ошибки, которые пробрасывать необходимо.
- **Пустой `catch` без логирования или реакции — нарушение.** Каждый `catch` либо логирует с контекстом, либо пробрасывает (`throw;` для сохранения stack trace, либо `throw new …(…)` для обёртки с человеческим сообщением), либо возвращает осмысленный fallback.
- **Лог-сообщения внутри `try` — кратко.** Только имя операции и ключевые параметры (`"SetupPrintSetting failed for {Format} on {Printer}"`). Stack trace, InnerException, параметры окружения — в `errorDetails` для дебага, не в каждом `try`.

## Resource Management

- **Все `IDisposable` оборачиваются в `using` или `using var`.** Без исключений. Категории: подключения к БД (`SqlConnection`, `DbContext`, `OracleConnection`), транзакции (`DbTransaction`, `SqlTransaction`, любой `ITransaction`), потоки (`Stream`, `StreamReader`, `StreamWriter`, `BinaryReader`, `BinaryWriter`), HTTP (`HttpClient`, `HttpResponseMessage`), любой Revit API-объект с `IDisposable` (`Transaction`, `SubTransaction`, `FailureHandlingOptions`, …). Единственное исключение — объекты, чей жизненный цикл управляется DI-контейнером.
- **`new HttpClient()` в коде приложения — запрещён.** Используйте `IHttpClientFactory` или singleton-инстанс, иначе socket exhaustion под нагрузкой.
- **Mutex/Semaphore сбрасываются через `try/finally` или `using`.** `Mutex.ReleaseMutex()` / `Semaphore.Release()` всегда в `finally`.
- **Парные операции (Open/Close, Acquire/Release) — атомарны относительно исключений.** Первая операция выбросила → не выполнять парную «очистку» вручную.

## LINQ & Collections

- Method syntax only — no query syntax (`from x in y where ...`).
- Prefer `IEnumerable<T>` over `List<T>` when immediate materialization not needed.
- No `.ToList()` without reason.
- Prefer `.Any()` for general `IEnumerable<T>`. `.Count > 0` only when type statically known to be `ICollection<T>` / `List<T>` in hot paths.
- Prefer `.FirstOrDefault(predicate)` over `.Where(predicate).FirstOrDefault()`.
- NEVER LINQ inside tight loops or hot paths — materialize once outside loop.
- Max 3 chained operators before extracting to named variable or method.
- String concatenation in loops uses `StringBuilder`.

## Performance

- No temporary object allocation in tight loops over large collections.
- Cache expensive computations within single operation scope.
- `Span<T>` / `Memory<T>` for temporary calculations over arrays and strings where applicable.
- Profile before optimizing — no blind optimization.
- **Reuse result already held — never re-derive via second call.** Variable already holds method output (`var request = ExportRequest.FromRevitPath(...)`) → pass that variable onward; don't call same factory/getter again later in same flow. Same one level down: method A computes `out sectionName` on line 1, method B on line 2 must not re-derive `sectionName` by calling same getter again — pass value through.

```csharp
// ✗ — GetBaseDirectory(path) walks the directory tree twice
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string _);
_ = DirectoryLocator.GetBaseDirectory(path, out string sectionName);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),

// ✓ — sectionName computed once, reused
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string sectionName);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),
```

## Code Quality

- **DRY** — one source of truth. Two or more identical fragments must be extracted.
  - Signs of violation:
    - Same `if`/`switch`/validation in two or more places.
    - Constants or format mappings live both in code and config.
    - Two methods in different classes differ only by name.
- **YAGNI** — minimal solution for current task:
  - No unused flags, parameters, DI registrations, or packages.
  - No dead code — remove unused classes, methods, and DI registrations immediately.
- **KISS** — fewer than two copies → inline; real duplication → extract.
- **Prefer explicit over implicit:**
  - Explicit DI registration over auto-scanning.
  - Explicit parameters over broad configuration surfaces.
  - Direct calls over unnecessary abstraction chains.
- **Single Responsibility** — each class and method has one job.
- **Dependency Inversion** — dependencies via constructor injection, not `new` or statics.
- **Wrapper-класс, который только делегирует вызовы в другой класс без добавления логики — нарушение DRY/SRP.** Промежуточный слой без поведения — лишний indirection. Легитимные причины оставить wrapper-класс:
  - контракт внешнего интерфейса (например, `LoggerFactory.LoggerAdapter<T>` для MEL `ILogger<T>`);
  - DI-шов между конкретным классом и интерфейсом в composition root;
  - стабилизационный фасад для cross-Revit-version compat в `RevitUtils` (см. `RevitUtils/AGENTS.md`).
  
  Класс помечается `// WHY: <контракт | DI-шов | version-stability>` над каждым wrapper-методом. Без комментария — нарушение.
- **Redundant null-check на объекте, гарантированно non-null через DI или guard-clause выше — нарушение.** `ILogger<T>` приходит через `GetRequiredService` — проверять `if (logger is null)` не нужно. Nullable-анализатор уже отслеживает это; ручной `if`-чек создаёт шум.
- **Дублирование кода 3+ раза — извлекать в утилитный метод или `static`-класс.** Два раза — оставлять (KISS). Три и больше — нарушение DRY.
- **`StringBuilder` обязателен для конкатенации в циклах.** `s += x` в `for` создаёт новую строку на каждой итерации (квадратичная сложность). Используйте `StringBuilder` или `string.Join`.
- **Никогда `async void`.** Только `async Task` / `async Task<T>`. `async void` нельзя `await`-нуть, исключения из него попадают в `SynchronizationContext` и крашат процесс. Исключение — обработчики событий с явным `try/catch` внутри.

## Comments

- All explanatory comments in code, including XML-doc and `// WHY:`, in Russian.
- Comments concise and clear: one short, unambiguous phrase.
- No comments explaining WHAT code does — identifiers cover that.
- Comments only for WHY: hidden constraints, non-obvious invariants, workarounds for platform/API bugs.
- No `TODO`/`FIXME` in commits — file task in issue tracker instead.

### XML-doc comments (`///`)

XML-doc only in `<summary>` form, only on public APIs:

```csharp
/// <summary>Сохраняет документ по указанному пути с указанными опциями.</summary>
public static void SaveAs(Document doc, string filePath, WorksharingSaveAsOptions? options = null, int maxBackups = 25)
```

- Only `<summary>` tag — single line, in Russian.
- Forbidden: `<remarks>`, `<param>`, `<returns>`, `<exception>`, `<example>`, `<typeparam>`, `<value>`.
- Forbidden nested XML tags inside `<summary>`: `<see cref>`, `<paramref>`, `<c>`, `<typeparamref>` — plain text only.
- Method signature needs clarification → give expressive names instead. Duplicating in XML-doc forbidden.
- No XML-doc on `private`/`internal` members.
- XML-doc is public API contract. Don't write on methods not part of module's public contract.

### Inline comments (`//`)

- Allowed for non-obvious decisions, workarounds for known Revit API bugs, links to external references (issue tracker, RFC).
- Format: `// <short explanation>`. Multi-line block allowed, but every line must carry meaning.
- Don't duplicate XML-doc comment with inline comment on same entity.

### `// WHY:`-комментарии для wrapper-методов и wrapper-классов

Когда wrapper-метод или wrapper-класс допустим по одной из причин из [Wrapper methods](#wrapper-methods), над ним ставится однострочный комментарий:

```csharp
// WHY: <контракт | DI-шов | version-stability>
public X Method() => Other.X();
```

Примеры:

```csharp
// WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger
public bool IsEnabled(LogLevel logLevel) => log.IsEnabled(logLevel);
```

Правила:
- Только для wrapper-методов из исключений. Не комментировать у методов с реальной логикой.
- Только `// WHY:`, без XML-doc, без `<remarks>`, без `<summary>`-дублирования.
- Текст — на русском, одна строка, ≤ 80 символов.
- Над каждым wrapper-методом класса отдельный `// WHY:`. Не один на весь класс.

## File & Type Organization

- One public type per file; filename matches type name.
- Prefer a flat folder structure wherever possible.
- Member order, top to bottom:
  1. Nested types (classes, enums, delegates), events.
  2. Fields — `const` and `static readonly` first, then instance fields.
  3. Constructors and destructors.
  4. Properties.
  5. Methods.
  - Within each group, order by accessibility: `public` → `internal` → `protected` → `private`.
  - Group interface implementations together where possible.
- No `#region` blocks. If a chunk of code is cohesive enough to wrap in a `#region`, that's usually a sign it belongs in its own class instead.
- Implicit usings enabled globally — do NOT duplicate standard `using` directives.

## Revit API

Rules specific to Revit add-in development.

- NEVER `async/await` inside `Execute` methods — Revit commands run on UI thread.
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

- `[Transaction(TransactionMode)]` + `[Regeneration(RegenerationOption)]` on dispatched commands (Revit requires via reflection).
- Access Revit context via `CommandContext` (`Document`, `UiDocument`, `ActiveView`, `Selection`). No static `Context.UiApplication`.
- Cache expensive Revit data (geometry, parameters, levels) within single command execution.
- Use `Nice3point.RevitExtensions` helpers — never duplicate Revit API patterns manually.
- No `doc.Delete()` without backup or explicit user confirmation.
- `element.FindParameter(name)` not `LookupParameter`. `id.ToElement<T>(doc)` not `doc.GetElement(id) as T`.
- **Use `ExternalEvent` to safely execute Transactions and modify Revit document from background threads, modal dialogs, or external UI.**

## Tooling & Organization

- Enforce rules via `.editorconfig` and Roslyn Analyzers (e.g., `SonarAnalyzer.CSharp`, `Meziantou.Analyzer`) — IDE catches violations automatically.
- Use `GlobalUsings.cs` for project-wide common namespaces — keeps individual files clean.
