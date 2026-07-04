# C# Coding Style Guide

## Programming Priorities

Apply in this order; the higher one wins on conflict:

1. **Stability** — correctness and predictable behavior on all supported frameworks (`net47`, `net48`, `net8.0-windows`) and Revit versions. Working on all targets beats elegant on one.
2. **Simplicity** — minimum code for maximum functionality. No speculative abstractions, no boilerplate for hypothetical needs. Simpler cross-framework solution beats a clever modern API.
3. **Performance** — efficient algorithms, no unnecessary allocations — only after 1 and 2 are satisfied. Optimize proven hot paths only.

Tie-breaker only — not license to neglect any of them.

## Core Rule

- Code must be as simple as possible while still working correctly.
- Prefer the simplest solution stable across all target frameworks: `net47`, `net48`, `net8.0-windows`.
- Avoid clever abstractions, unnecessary indirection, and framework-specific APIs unless the task requires them.
- If a modern C# or .NET API isn't available on every target framework, use a compatible alternative or guard it with conditional compilation.
- Stability across all supported Revit versions is more important than stylistic elegance.

## Naming

- Types, methods, properties: `PascalCase`.
- Private fields: `_camelCase`.
- Local variables, parameters: `camelCase`.
- Constants: `PascalCase` (NOT `ALL_CAPS`).
- Interfaces: `I` prefix — `IExportProcessor`, `IRepository`.
- Identifiers must be descriptive and self-evident. Prefer clarity over brevity. Exceptions: loop counters (`i`, `j`, `k`) and industry-standard abbreviations (`ctx`, `cfg`, `app`, `msg`, `path`, `id`, `dto`, `db`).
- NEVER use non-standard abbreviations: `prcs`, `expt`, `hndlr`, `mgr2`, `svc2` — forbidden.
- Avoid repeating the class name in member names: `OrderService._service` → wrong; `OrderService._repo` → correct.
- Names must be self-evident — if a name needs a comment, rename it.

## Declarations & Modern C#

- Use **file-scoped namespaces** (`namespace MyApp;`) to reduce nesting.
- Use `var` when type is obvious from the RHS; explicit type otherwise.
- Prefer `string`/`int`/`bool` over `String`/`Int32`/`Boolean`.
- `readonly` on fields that never change after construction.
- `sealed` on classes not designed for inheritance.
- Use `record` for immutable DTOs and value objects. Use standard `class` for EF Core entities or mutable state.
- Use C# 8+ **`using` declarations** (`using var stream = ...;`) instead of nested `using` blocks to reduce vertical nesting.

## Constructors

- PREFER **primary constructor** syntax for classes that only store injected dependencies. Use `_camelCase` directly in the signature to treat them as captured private fields:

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

- Use a traditional constructor only when the body contains logic beyond field assignment.

## Async & Concurrency

- Suffix methods returning `Task` or `ValueTask` with `Async` (except `Main` or top-level statements).
- NEVER use `async void` (except for UI event handlers).
- Prefer `ValueTask` over `Task` in hot paths where the result is often completed synchronously.
- Use `ConfigureAwait(false)` in library/background code to avoid `SynchronizationContext` overhead.

## Method Design

- Max ~30 lines per method; above ~80 lines is a strong split signal.
- Single responsibility — the method name describes exactly what it does.
- **No overloads for optional behaviour** — one signature with the full set of parameters the method needs. Use default values (`bool includeLog = false`) instead of overloads that differ only by which parameters they expose or forward. Overloads are allowed only when the parameter types genuinely differ (e.g. `string` vs `Stream`).

### Wrapper methods

A wrapper method is one whose body is a single forward to another method, with no added logic (no transformation, no validation, no logging, no exception translation, no orchestration). Inline the call at the call site.

```csharp
// ✗ — pure forward, no value
public CommandContext CreateContext(ExternalCommandData data) => CommandContext.Create(data);

// ✓ — inlined at the (single) call site
var context = CommandContext.Create(commandData);
```

The rule covers all of the following forms — they are the same anti-pattern:

- Expression-bodied method: `public X Method() => _inner.X();` or `public X Method(args) => Other.Method(args);` where all arguments are forwarded verbatim.
- Block-bodied method: `{ return _inner.X(args); }` or `{ _inner.X(); }`.
- Computed property on a record/DTO: `public bool HasFailures => Errors.HasErrors;` when the call site already has `Errors` in hand.
- Static property that exposes a private static field with no transformation: `public static IReadOnlyList<T> All => _items;` over a `private static readonly` field of the same type.
- Extension method whose `this` receiver is discarded (`_`). A discarded receiver is not an extension method — it is a static call dressed up as one. Drop the `this`, drop the `_`, call the static method directly.

```csharp
// ✗ — discarded receiver, smells like extension but is a static call
public static THandler ResolveHandler<THandler>(this ExternalCommandData _)
    where THandler : class, ICommandHandler
    => HandlerRegistry.Resolve<THandler>();

// ✓ — static call at the (single) call site
var handler = HandlerRegistry.Resolve<THandler>();
```

#### Exceptions — when a wrapper is acceptable

A wrapper is acceptable when it exists to satisfy one of the following external contracts. In every such case, the method MUST carry a `// WHY:` comment in Russian naming the contract; no XML-doc, no remarks.

- **Interface contract** — the method exists only because an external interface (`ILogger<T>`, `IExternalCommand`, …) requires it. Collapse the wrapper only if the interface is also collapsed.
- **DI seam** — a thin adapter from a concrete class to an interface registered in the composition root. Mark it `internal sealed` if the seam is private; collapse it when the seam is removed.
- **Cross-version stability** — a `RevitUtils` helper that exposes a Nice3point.RevitExtensions API on every supported Revit version. Per `RevitUtils/AGENTS.md`, these cannot be deleted or renamed without an `[Obsolete]` + forwarding shim, so a thin pass-through is the correct maintenance state until the shim is consumed.
- **`override` базового виртуального метода** — `ToString()`, `Equals(object)`, `Dispose()`, `GetHashCode()` и т.п. Это контракт `System.Object` / `IDisposable`, не wrapper. Не рефакторить «чтобы убрать обёртку».
- **Template-метод в абстрактном базовом классе** — не-`virtual` реализация в `abstract`-базе, использующая `abstract`-свойство наследника. Наследник не должен переопределять такой метод: если переопределяет, значит логика специфична — переносите её в наследника и помечайте метод `abstract`. Пример: `SheetProcessorBase.Execute` живёт в базе, а `ExportCore` — `abstract`, потому что зависит от формата экспорта.

If none of the four exceptions applies, the wrapper is a violation — inline the call.

- **No dead parameters** — every parameter MUST be used inside the method body. Accepted-but-dropped parameters (never read, never forwarded) are FORBIDDEN — remove or wire them through.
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

### Formatting

- All parameters go on a single line (horizontal). The hard limit of 5 parameters makes wrapping unnecessary.

```csharp
	void Export(string path, bool overwrite, Encoding encoding) { }                          // ✓
	void Export(string path, bool overwrite, Encoding encoding, ExportOptions options) { }    // ✓
```

### Hard Limit

- **Maximum 5 parameters per method.** If a method needs 6 or more parameters, extract the related parameters into a DTO (`record` or options class). The limit includes primary constructor parameters:

```csharp
// ✗
void Process(string path, bool color, int dpi, bool overwrite, string format, bool addBookmarks) { }

// ✓
void Process(string path, ExportOptions options) { }

public record ExportOptions(bool Color, int Dpi, bool Overwrite, string Format, bool AddBookmarks);
```

### DTO Enrichment Instead of Tuple Passthrough

If a DTO already has a property for auxiliary data, set it there directly — do **not** carry it alongside in a tuple. Passing `List<(Dto, string Extra)>` when `Dto.Extra { get; set; }` already exists duplicates structure and complicates method signatures.

```csharp
// ✗ — TempFilePath already exists on SheetModel, but is carried separately in a tuple
List<(SheetModel Sheet, string TempFilePath)> printed = [];
printed.Add((sheet, tempFile));
// PdfMerger signature: IReadOnlyList<(SheetModel Sheet, string TempFilePath)>

// ✓ — SheetModel.TempFilePath is populated in-place; the list holds SheetModel only
List<SheetModel> printed = [];
sheet.TempFilePath = tempFile;
printed.Add(sheet);
// PdfMerger signature: IReadOnlyList<SheetModel>
```

**Rule:** if a DTO has a setter for data you're about to tuple-pack — skip the tuple, assign into the DTO instead. Downstream consumers (`PdfMerger`, sorter, cleanup) then read `sheet.TempFilePath` directly instead of unpacking a tuple.

## Null Safety & Exceptions

- Nullable reference types should be enabled globally in `Directory.Build.props` — DO NOT add `#nullable enable` to individual files.
- NEVER add null guards for DI-injected parameters — guaranteed non-null by `GetRequiredService`.
- NEVER add null guards for values the compiler/nullable-analysis already tracks as non-null.
- Use `ArgumentNullException.ThrowIfNull(param)` for public API boundaries instead of manual `if` checks.
- Add null checks ONLY at system boundaries: user input, deserialized JSON, external API responses.

## Logging

- Use `Microsoft.Extensions.Logging.ILogger<T>` via constructor injection.
- Log only at meaningful boundaries: entry/exit of significant operations, error paths, external I/O, observable state changes.
- NEVER log inside tight loops — one summary log after the loop.
- NEVER use string interpolation — use named structured placeholders:

```csharp
_logger.LogInformation("Processed {Count} orders in {ElapsedMs} ms", count, elapsed); // ✓
_logger.LogInformation($"Processed {count} orders");                                    // ✗
```

- Level rules:
  - `LogDebug` — trace data, internal state, values useful only during debugging.
  - `LogInformation` — observable progress, successful operations that matter to operators.
  - `LogWarning` — recoverable issues, degraded mode, unexpected but non-fatal state.
  - `LogError` — failures that require attention; always include exception when available.
- One log per operation at the highest relevant level — do NOT duplicate the same event up the call stack.

## Error Handling

- **Setup code must throw, not catch.** `try/catch` is for operation code (I/O, network, third-party calls whose failure is expected and recoverable). It is NOT for setup code — any call that configures the application, its dependencies, or the environment it runs in. If a setup call fails, the system is misconfigured; let the exception propagate so the stack trace points at the root cause during debug. A swallowed setup exception turns a 5-second fix into hours of guessing. This applies to printer drivers, registry, `PrintManager.Apply`, WinSpool, mutex acquire, file logger init, DI composition, config loading, and any other third-party API initialization.
- Use `try/catch` only around external/unpredictable code: external APIs, file I/O, third-party libraries. Convert failures into `ExportResult.Failure(...)` only at the user-facing orchestration boundary, never inside the setup call itself.
- At most one `try/catch` per method unless there is a strong reason.
- Empty `catch { }` is FORBIDDEN — always log with context or rethrow:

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

- No `Debug.Fail` / `Debug.WriteLine` in production code except under `#if DEBUG` with a WHY comment.
- **`catch (Exception)` без type-фильтра — нарушение.** Ловите конкретный тип (`IOException`, `InvalidOperationException`, `AbandonedMutexException`, …). Если нужно поймать «почти всё» — используйте `when (ex is not OutOfMemoryException and not StackOverflowException)`. Голый `catch (Exception)` скрывает ошибки, которые пробрасывать необходимо (setup-сбои, программные баги, OOM-условия).
- **Пустой `catch` без логирования или реакции — нарушение.** Каждый `catch` либо логирует с контекстом, либо пробрасывает (`throw;` для сохранения stack trace, либо `throw new …(…)` для обёртки с человеческим сообщением), либо возвращает осмысленный fallback. «Проглотить и идти дальше» — самый частый источник трудно-диагностируемых багов.
- **Лог-сообщения внутри `try` — кратко.** Только имя операции и ключевые параметры (`"SetupPrintSetting failed for {Format} on {Printer}"`). Stack trace, InnerException, параметры окружения — в `errorDetails` для дебага, не в каждом `try`.

## Resource Management

- **Все `IDisposable` оборачиваются в `using` или `using var`.** Без исключений. Категории: подключения к БД (`SqlConnection`, `DbContext`, `OracleConnection`), транзакции (`DbTransaction`, `SqlTransaction`, любой `ITransaction`), потоки (`Stream`, `StreamReader`, `StreamWriter`, `BinaryReader`, `BinaryWriter`), HTTP (`HttpClient`, `HttpResponseMessage`), любой Revit API-объект с `IDisposable` (`Transaction`, `SubTransaction`, `FailureHandlingOptions`, …). Единственное исключение — объекты, чей жизненный цикл управляется DI-контейнером.
- **`new HttpClient()` в коде приложения — запрещён.** Используйте `IHttpClientFactory` или singleton-инстанс, иначе socket exhaustion под нагрузкой.
- **Mutex/Semaphore сбрасываются через `try/finally` или `using`.** `Mutex.ReleaseMutex()` / `Semaphore.Release()` всегда в `finally`, чтобы быть уверенным в освобождении при исключении.
- **Парные операции (Open/Close, Acquire/Release) — атомарны относительно исключений.** Если первая операция выбросила, не выполнять парную «очистку» вручную — это не та точка, где мы что-то захватили.

## LINQ & Collections

- Method syntax only — no query syntax (`from x in y where ...`).
- Prefer `IEnumerable<T>` over `List<T>` when immediate materialization is not needed.
- Do NOT call `.ToList()` without a reason.
- Prefer `.Any()` for general `IEnumerable<T>`. Use `.Count > 0` only when the type is statically known to be `ICollection<T>` / `List<T>` in hot paths.
- Prefer `.FirstOrDefault(predicate)` over `.Where(predicate).FirstOrDefault()`.
- NEVER use LINQ inside tight loops or hot paths — materialize once outside the loop.
- Max 3 chained operators before extracting to a named variable or method.
- String concatenation in loops uses `StringBuilder`.

## Performance

- Avoid temporary object allocation in tight loops over large collections.
- Cache expensive computations within a single operation scope.
- Use `Span<T>` / `Memory<T>` for temporary calculations over arrays and strings where applicable.
- Profile before optimizing — do not optimize blindly.
- **Reuse a result you already hold — never re-derive it via a second call.** If a variable already holds the output of a method (`var request = ExportRequest.FromRevitPath(...)`), pass that variable onward; do not call the same factory/getter again later in the same flow just because the call site changed. Same rule one level down: if method A computes `out sectionName` on line 1, method B on line 2 must not re-derive `sectionName` by calling the same getter again — pass the value through.

```csharp
// ✗ — IsColorEnabled(path) re-walks the directory tree that GetBaseDirectory already walked
BaseDirectory = DirectoryLocator.GetBaseDirectory(path, out string _),
IsColorEnabled = DirectoryLocator.IsColorEnabled(path),

// ✓ — sectionName computed once, reused
string baseDirectory = DirectoryLocator.GetBaseDirectory(path, out string sectionName);
BaseDirectory = baseDirectory,
IsColorEnabled = DirectoryLocator.IsColorSection(sectionName),
```

## Code Quality

- **DRY** — one source of truth. Two or more identical fragments must be extracted.
  - Signs of violation:
    - The same `if`/`switch`/validation appears in two or more places.
    - Constants or format mappings live both in code and config.
    - Two methods in different classes differ only by name.
- **YAGNI** — minimal solution for the current task:
  - No unused flags, parameters, DI registrations, or packages.
  - No dead code — remove unused classes, methods, and DI registrations immediately.
- **KISS** — fewer than two copies → inline; real duplication → extract.
- **Prefer explicit over implicit:**
  - Explicit DI registration instead of auto-scanning.
  - Explicit parameters instead of broad configuration surfaces.
  - Direct calls instead of unnecessary abstraction chains.
- **Single Responsibility** — each class and method has one job.
- **Dependency Inversion** — dependencies come through constructor injection, not `new` or statics.
- **Wrapper-класс, который только делегирует вызовы в другой класс без добавления логики — нарушение DRY/SRP.** Промежуточный слой без поведения — это лишний indirection. Исключения и формальные правила — см. [Wrapper methods](#wrapper-methods) выше. Краткий список легитимных причин оставить wrapper-класс:
  - контракт внешнего интерфейса (например, `LoggerFactory.LoggerAdapter<T>` для MEL `ILogger<T>`);
  - DI-шов между конкретным классом и интерфейсом в composition root;
  - стабилизационный фасад для cross-Revit-version compat в `RevitUtils` (см. `RevitUtils/AGENTS.md`).
  
  В любом из этих случаев класс помечается `// WHY: <контракт | DI-шов | version-stability>` над каждым wrapper-методом. Без комментария «почему это обёртка» — нарушение.
- **Redundant null-check на объекте, гарантированно non-null через DI или guard-clause выше — нарушение.** Пример: `ILogger<T>` приходит через `GetRequiredService` — проверять `if (logger is null)` не нужно. Nullable-анализатор уже отслеживает это; ручной `if`-чек создаёт шум и провоцирует desync между комментарием и реальной гарантией.
- **Дублирование кода 3+ раза — извлекать в утилитный метод или `static`-класс.** Два раза — оставлять как есть (см. KISS). Три и больше — нарушение DRY.
- **`StringBuilder` обязателен для конкатенации в циклах.** `s += x` в `for` создаёт новую строку на каждой итерации (квадратичная сложность). Используйте `StringBuilder` или `string.Join`.
- **Никогда `async void`.** Только `async Task` / `async Task<T>`. `async void` нельзя `await`-нуть, исключения из него попадают в `SynchronizationContext` и крашат процесс. Исключение — обработчики событий, и то с явным `try/catch` внутри.

## Comments

- All explanatory comments in code, including XML-doc and `// WHY:`, must be written in Russian.
- Comments must be concise and clear: one short, unambiguous phrase without verbose explanations.
- No comments that explain WHAT the code does — identifier names already cover that.
- Comments only for WHY: hidden constraints, non-obvious invariants, workarounds for platform/API bugs.
- No `TODO`/`FIXME` in commits — file a task in the issue tracker instead.

### XML-doc comments (`///`)

XML-doc comments are used **only** in `<summary>` form and **only** on public APIs:

```csharp
/// <summary>Сохраняет документ по указанному пути с указанными опциями.</summary>
public static void SaveAs(Document doc, string filePath, WorksharingSaveAsOptions? options = null, int maxBackups = 25)
```

- Only the `<summary>` tag — a single line, written in Russian.
- Forbidden: `<remarks>`, `<param>`, `<returns>`, `<exception>`, `<example>`, `<typeparam>`, `<value>`.
- Forbidden nested XML tags inside `<summary>`: `<see cref>`, `<paramref>`, `<c>`, `<typeparamref>` — the description must be plain text.
- If a method signature needs clarification on parameters/return value/exceptions, give them expressive names instead. Duplicating that in XML-doc is forbidden.
- No XML-doc on `private`/`internal` members.
- XML-doc is the public API contract. Do not write XML-doc on methods that are not part of the module's public contract.

### Inline comments (`//`)

- Inline comments are allowed to explain non-obvious decisions, workarounds for known Revit API bugs, and links to external references (issue tracker, RFC).
- Format: `// <short explanation>`. A multi-line block is allowed, but every line must carry meaning.
- Do not duplicate an XML-doc comment with an inline comment on the same entity.

### `// WHY:`-комментарии для wrapper-методов и wrapper-классов

Когда wrapper-метод или wrapper-класс допустим по одной из причин из [Wrapper methods](#wrapper-methods) (контракт интерфейса, DI-шов, cross-version stability), над ним ставится однострочный комментарий формата:

```csharp
// WHY: <контракт | DI-шов | version-stability>
public X Method() => Other.X();
```

Примеры:

```csharp
// WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger
public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);
```

Правила:
- Только для wrapper-методов, перечисленных в исключениях. Не комментировать «почему» у методов, у которых есть реальная логика.
- Только `// WHY:`, без XML-doc, без `<remarks>`, без `<summary>`-дублирования.
- Текст — на русском, одна строка, ≤ 80 символов.
- Над каждым wrapper-методом класса ставится отдельный `// WHY:`. Не один комментарий на весь класс — это не объясняет, почему именно этот метод делегирует.

## File & Type Organization

- One public type per file; filename matches type name.
- Member order: fields → constructors → properties → public methods → private methods.
- No `#region` blocks.
- Implicit usings enabled globally — do NOT duplicate standard `using` directives.

## Revit API

Rules specific to Revit add-in development.

- NEVER use `async/await` inside `Execute` methods — Revit commands run on the UI thread.
- NEVER call `get_Geometry(new Options())` on every element — cache or pre-filter.
- NEVER use unfiltered `FilteredElementCollector` — always apply `OfClass`/`OfCategory`/`WherePasses` before materializing:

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

- Use `[Transaction(TransactionMode)]` + `[Regeneration(RegenerationOption)]` on dispatched commands (Revit requires these exact types via reflection).
- Access Revit context via `CommandContext` (`Document`, `UiDocument`, `ActiveView`, `Selection`). Do not use static `Context.UiApplication`.
- Cache expensive Revit data (geometry, parameters, levels) within a single command execution.
- Use `Nice3point.RevitExtensions` helpers — never duplicate Revit API patterns manually.
- No `doc.Delete()` without backup or explicit user confirmation.
- Use `element.FindParameter(name)` not `LookupParameter`. Use `id.ToElement<T>(doc)` not `doc.GetElement(id) as T`.
- **Use `ExternalEvent` to safely execute Transactions and modify the Revit document from background threads, modal dialogs, or external UI.**

## Tooling & Organization

- Enforce rules via `.editorconfig` and Roslyn Analyzers (e.g., `SonarAnalyzer.CSharp`, `Meziantou.Analyzer`) — IDE should catch violations automatically.
- Use a `GlobalUsings.cs` file for project-wide common namespaces to keep individual files clean.
