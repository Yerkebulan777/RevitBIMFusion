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

---

## 6. Profiling

| Tool | Use Case |
|------|----------|
| Visual Studio Diagnostic Tools | Quick analysis during debugging |
| dotTrace | Production CPU profiling |
| dotMemory | Memory leaks and GC analysis |
| BenchmarkDotNet | Microbenchmarks for critical paths; already listed in `Directory.Packages.props` |

Profile before optimizing. Do not optimize blindly.
