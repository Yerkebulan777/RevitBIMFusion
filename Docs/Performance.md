# Performance Guide

Performance guidance for RevitBIMFusion.

> Cross-target rules for .NET Framework 4.7/4.8 and .NET 8.0-windows are documented in [CONTRIBUTING.md](../CONTRIBUTING.md#cross-target-compatibility).

---

## 1. Element Collections

Prefer `IEnumerable<T>` over `List<T>` when immediate materialization is not required:

```csharp
var rooms = new FilteredElementCollector(doc)
    .OfClass(typeof(SpatialElement))
    .OfCategory(BuiltInCategory.OST_Rooms)
    .Cast<Room>()
    .Where(r => r.Area > 0);   // not materialized until foreach/ToList
```

- Do not call `.ToList()` without a reason.
- Use `Span<T>` / `Memory<T>` for temporary calculations over arrays and strings when it is compatible with the target framework.
- Avoid temporary object allocation in tight loops over large collections.

---

## 2. Transactions

Every transaction has overhead. Batch document changes:

```csharp
// Bad: N transactions
foreach (var elem in elements)
{
    using var t = new Transaction(doc, "Update");
    t.Start();
    elem.LookupParameter("Mark").Set(value);
    t.Commit();
}

// Good: one transaction
using var t = new Transaction(doc, "Batch Update");
t.Start();
foreach (var elem in elements)
    elem.LookupParameter("Mark").Set(value);
t.Commit();
```

---

## 3. Revit Data Caching

Geometry and parameter calls are expensive. Cache within a single command execution:

```csharp
var levelById = new FilteredElementCollector(doc)
    .OfClass(typeof(Level))
    .Cast<Level>()
    .ToDictionary(l => l.Id);
```

Use `WeakReference` only for large objects that can be recreated and may be released by the GC under pressure.

---

## 4. LINQ

- Avoid chains with multiple intermediate materializations.
- Prefer `.Any()` when you only need to know whether an enumerable has items.
- Prefer `.Count > 0` for collections that expose `Count`.
- Prefer `.FirstOrDefault(predicate)` over `.Where(predicate).FirstOrDefault()`.
- Split complex queries into named variables when it improves readability.

---

## 5. Multithreading

The Revit API is **not thread-safe**. Do not access `Document`, elements, parameters, views, or transactions from a background thread.

Allowed in background work:
- Pure calculations over primitive data such as numbers and strings.
- File I/O that does not touch the Revit API.

For CPU-heavy work without Revit API access, `Task.Run` is allowed, but apply results back on the Revit UI thread through `IExternalEventHandler`.

### 5.1 Async/Await and Revit Thread Context

`async/await` is **not recommended for Revit command handlers**. Reasons:

1. **Revit commands (`IExternalCommand`) run on the UI thread** and must remain synchronous. The `SynchronizationContext` is a `WindowsFormsSynchronizationContext` managed by Revit. Using `await` captures this context and resumes on the UI thread, which is technically safe — but the architectural cost of propagating `async Task<>` through the entire call chain (handler → service → processor → interface) outweighs the benefit in most cases.

2. **`async/await` does not make Revit API calls thread-safe.** The Revit API still requires all calls on the UI thread. `await` does not change this constraint — it only frees the UI thread during the awaited operation. If the operation needs to call back into Revit, it must marshal back to the UI thread.

3. **`Task.Delay` is preferred over `Thread.Sleep` only when the caller is already async.** In synchronous code (the common case), `Thread.Sleep` is simpler and correct. The practical delay is bounded and small (up to about 6s in `FileValidator.VerifyFileWithRetry`).

#### Decision: `FileValidator.VerifyFileWithRetry` — Thread.Sleep retained

`FileValidator.VerifyFileWithRetry` polls for a temp PDF file after `PrintManager.SubmitPrint`. Virtual printers (PDF24, PDFCreator) write the file asynchronously through the Windows Spooler, so polling is required.

- The method contains **zero Revit API calls** — only `File.Exists`, `FileStream` open, and `stream.Length`.
- Switching to `async` + `Task.Delay` would require propagating `Task<>` through 5+ layers: `TryPrintSingleSheet` → `SheetExportService.ExportSheets` → `PrintFormatGroup` → `ExportCore` → `SheetProcessorBase.Execute` → `IExportProcessor.Execute`.
- Typical wait time: **about 1s** (initial printer-spool wait), rarely up to about 6s (1s initial wait + 50 attempts × 100ms).

**Verdict:** Keep `Thread.Sleep`. The propagation cost of async across the entire pipeline does not justify replacing this bounded synchronous wait.

If in the future the pipeline becomes natively async (e.g., for a non-Revit backend), the conversion would start from the innermost I/O operation:

```csharp
// If/When converted:
public static async Task<bool> VerifyFileWithRetryAsync(
    string filePath, ILogger? logger = null,
    int retries = 5, int delayMs = 100)
{
    for (int attempt = 1; attempt <= retries; attempt++)
    {
        if (File.Exists(filePath))
        {
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
                if (fs.Length > 0) return true;
            }
            catch (IOException) { /* locked — retry */ }
        }
        if (attempt < retries)
            await Task.Delay(delayMs); // не блокирует UI-поток
    }
    return false;
}
```

> See [`Docs/RetryPattern.md`](RetryPattern.md) for the exponential-backoff proposal (not implemented).

---

## 6. Profiling

| Tool | Use Case |
|------|----------|
| Visual Studio Diagnostic Tools | Quick analysis during debugging |
| dotTrace | Production CPU profiling |
| dotMemory | Memory leaks and GC analysis |
| BenchmarkDotNet | Microbenchmarks for critical paths; already listed in `Directory.Packages.props` |

Profile before optimizing. Do not optimize blindly.
