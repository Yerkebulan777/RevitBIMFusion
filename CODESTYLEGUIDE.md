# C# Coding Style Guide

## Programming Priorities

When making any implementation decision, apply priorities **in order** — higher wins when they conflict:

1. **Stability** — correctness and predictable behavior on all supported frameworks (`net47`, `net48`, `net8.0-windows`) and Revit versions. A working solution on all targets beats an elegant one on one.
2. **Simplicity** — minimum code for maximum functionality. No speculative abstractions, no boilerplate for hypothetical needs. Simpler cross-framework solution beats clever modern API.
3. **Performance** — efficient algorithms, avoid unnecessary allocations — but only after 1 and 2 are satisfied. Optimize proven hot paths only; see [`Docs/Performance.md`](Docs/Performance.md).

These are a decision tie-breaker, not permission to neglect any of them.

## Core Rule

- Code must be as simple as possible while still working correctly.
- The preferred solution is the simplest stable solution that works across all target frameworks: `net47`, `net48`, and `net8.0-windows`.
- Avoid clever abstractions, unnecessary indirection, and framework-specific APIs unless they are required for the task.
- If a modern C# or .NET API is not available on every target framework, use a compatible implementation or guard it with explicit conditional compilation.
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
- Wrapper methods that only delegate without adding logic are FORBIDDEN — inline the call instead.
- **No overloads for optional behaviour** — design one signature with the full set of parameters the method actually needs. Use default values (`bool includeLog = false`) instead of creating multiple public overloads that differ only by which parameters they expose or forward. Overloads are permitted only when the parameter types genuinely differ (e.g. `string` vs `Stream`).
- **No dead parameters** — every parameter in every signature MUST be used inside the method body. A parameter that is accepted but silently dropped (never read, never forwarded) is FORBIDDEN. Remove it or wire it through.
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

- Все параметры — в одну строку (горизонтально). Хард-лимит в 5 параметров делает переносы излишними.

```csharp
void Export(string path, bool overwrite, Encoding encoding) { }                          // ✓
void Export(string path, bool overwrite, Encoding encoding, ExportOptions options) { }    // ✓
```

### Hard Limit

- **Maximum 5 parameters per method.** Если методу требуется 6 и более параметров — извлеките связанные параметры в DTO (`record` или options-класс). Лимит включает параметры primary constructor:

```csharp
// ✗
void Process(string path, bool color, int dpi, bool overwrite, string format, bool addBookmarks) { }

// ✓
void Process(string path, ExportOptions options) { }

public record ExportOptions(bool Color, int Dpi, bool Overwrite, string Format, bool AddBookmarks);
```

### DTO Enrichment Instead of Tuple Passthrough

When a DTO already has a property for auxiliary data, set it on the DTO directly — do **not** carry it alongside in a tuple. Passing `List<(Dto, string Extra)>` when `Dto.Extra { get; set; }` already exists is structural duplication that multiplies change points and complicates method signatures.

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

**Rule:** if a DTO has a setter for data you are about to carry alongside in a tuple — remove the tuple and assign the value into the DTO. Every downstream consumer (`PdfMerger`, sorter, cleanup) reads `sheet.TempFilePath` directly instead of unpacking a tuple.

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

- Prefer guard clauses over exception-driven control flow.
- Use `try/catch` only around external/unpredictable code: external APIs, file I/O, third-party libraries.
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

## Comments

- Все комментарии — на русском языке.
- Комментарии лаконичные: одна короткая фраза, без многословных пояснений.
- Никаких комментариев, объясняющих ЧТО делает код — для этого есть имена идентификаторов.
- Комментарии только для ПОЧЕМУ: скрытые ограничения, неочевидные инварианты, обходы багов в платформе/API.
- Никаких `TODO`/`FIXME` в коммитах — создавайте задачу в issue-трекере.

### XML-doc комментарии (`///`)

XML-doc комментарии используются **только** в формате `<summary>` и **только** на публичных API:

```csharp
/// <summary>Сохраняет документ по указанному пути с указанными опциями.</summary>
public static void SaveAs(Document doc, string filePath, WorksharingSaveAsOptions? options = null, int maxBackups = 25)
```

- Только тег `<summary>` — одна строка на русском.
- Запрещены: `<remarks>`, `<param>`, `<returns>`, `<exception>`, `<example>`, `<typeparam>`, `<value>`.
- Запрещены вложенные XML-теги внутри `<summary>`: `<see cref>`, `<paramref>`, `<c>`, `<typeparamref>` — описание должно быть plain text.
- Если сигнатура метода требует пояснений по параметрам/возврату/исключениям — дайте им выразительные имена. Дублировать их в XML-doc запрещено.
- На `private`/`internal` членах XML-doc не пишется.
- XML-doc — это контракт публичного API. Не используйте XML-doc на методах, которые не являются частью публичного контракта модуля.

### Inline-комментарии (`//`)

- Inline-комментарии допустимы для пояснения неочевидных решений, обходов известных багов Revit API, и привязки к внешнему коду (issue-трекер, RFC).
- Формат: `// <краткое пояснение>`. Блок из нескольких строк допустим, но каждая строка должна нести смысл.
- Не дублируйте XML-doc inline-комментарием на той же сущности.

## File & Type Organization

- One public type per file; filename matches type name.
- Member order: fields → constructors → properties → public methods → private methods.
- No `#region` blocks.
- Implicit usings enabled globally — do NOT duplicate standard `using` directives.

## Revit API

Rules specific to Revit add-in development.

- NEVER use `async/await` inside `Execute` methods — Revit commands run on the UI thread.
- NEVER use `Thread.Sleep()` or `SpinWait` on the Revit UI thread — freezes Revit.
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
