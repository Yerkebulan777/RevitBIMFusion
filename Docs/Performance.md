# Performance Guide

Рекомендации по производительности и управлению памятью в RevitBIMFusion.

> Правила кроссплатформенности (.NET 4.8 / .NET 8.0) — в [CONTRIBUTING.md](../CONTRIBUTING.md#кроссплатформенность-net-framework-48--net-80).

---

## 1. Работа с коллекциями элементов

Предпочитать `IEnumerable<T>` вместо `List<T>` — отложенная материализация не загружает лишнего в память:

```csharp
var rooms = new FilteredElementCollector(doc)
    .OfClass(typeof(SpatialElement))
    .OfCategory(BuiltInCategory.OST_Rooms)
    .Cast<Room>()
    .Where(r => r.Area > 0);   // не материализуется до foreach/ToList
```

- Не вызывать `.ToList()` без причины
- `Span<T>` / `Memory<T>` для временных вычислений над массивами и строками
- Не создавать временные объекты в tight loops при больших коллекциях

---

## 2. Транзакции

Каждая транзакция — overhead. Батчить изменения:

```csharp
// Плохо: N транзакций
foreach (var elem in elements)
{
    using var t = new Transaction(doc, "Update");
    t.Start();
    elem.LookupParameter("Mark").Set(value);
    t.Commit();
}

// Хорошо: 1 транзакция
using var t = new Transaction(doc, "Batch Update");
t.Start();
foreach (var elem in elements)
    elem.LookupParameter("Mark").Set(value);
t.Commit();
```

---

## 3. Кэширование данных Revit

Геометрия и параметры — дорогие вызовы. Кэшировать в рамках одной команды:

```csharp
// Получить один раз, использовать много раз
var levelById = new FilteredElementCollector(doc)
    .OfClass(typeof(Level))
    .Cast<Level>()
    .ToDictionary(l => l.Id);
```

`WeakReference` для кэширования крупных объектов, которые GC может освободить при давлении.

---

## 4. LINQ

- Избегать цепочек с множеством промежуточных материализаций
- `.Any()` вместо `.Count() > 0`
- `.FirstOrDefault()` вместо `.Where(...).First()`
- При сложных запросах — разбить на именованные переменные для читаемости

---

## 5. Многопоточность

Revit API **не thread-safe**. Нельзя обращаться к `Document`, элементам, параметрам из фонового потока.

Допустимо в фоне:
- Чистые вычисления над примитивными данными (числа, строки)
- I/O (чтение/запись файлов) без Revit API

Для CPU-тяжёлых задач без Revit API — `Task.Run` разрешён, но результат применять обратно на UI-потоке через `IExternalEventHandler`.

---

## 6. Профилирование

| Инструмент | Когда |
|-----------|-------|
| **Visual Studio Diagnostic Tools** | Быстрый анализ во время отладки |
| **dotTrace** | Production-профилирование CPU |
| **dotMemory** | Утечки памяти, анализ GC |
| **BenchmarkDotNet** | Микробенчмарки критических путей (уже в `Directory.Packages.props`) |

Профилировать до оптимизации — не оптимизировать вслепую.
