# Рекомендации по проекту

> Актуально на: 2026-06-16 | Версия: v0.6

---

## 1. Приоритет дальнейших работ

Текущий статус: **M0 (Critical fixes) ✅ + M1 (DI/гигиена) ✅ + 3 кнопки экспорта ✅ + M2.6 (PDF printer migration) 🔄**

> **Ключевое изменение:** M2.6 (PDF printer migration) поднят на первое место — критическая проблема параллельного экспорта и отсутствие PDF на Revit 2019.

| Рекомендация | Приоритет | Почему | Куда смотреть |
|-------------|-----------|--------|---------------|
| **🔴 M2.6 — PDF printer migration** | 🔴 **Срочно (неделя)** | Замена `doc.Export` с `PDFExportOptions` на печать через виртуальный принтер. Решает проблему перекрёстного загрязнения листов при параллельном экспорте и добавляет PDF на Revit 2019. | [`ROADMAP.md → M2.6`](../ROADMAP.md) · [`pdf-export-printer-spec.md`](../pdf-export-printer-spec.md) |
| **CI/CD — GitHub Actions** | ✅ **Готово** | Matrix R19/R23/R26 — `.github/workflows/build.yml` | |
| **M0.5 — Dead code cleanup** | 🟠 Средний | NuGet-зависимости, Qodana baseline | [`ROADMAP.md → M0.5`](../ROADMAP.md) |
| **M0.6 — AppDomain safety** | 🟠 Средний | Остаток: smoke-тест в Revit | [`ROADMAP.md → M0.6`](../ROADMAP.md) |
| **M2 — UX-фиксы** | 🟢 Низкий | `StopOnFirstError` отложен до v1.0-cleanup | [`ROADMAP.md → M2`](../ROADMAP.md) |
| **M4 — Logging audit** | 🟠 Средний | 16 `LogX` на 80 файлов — диагностика | [`ROADMAP.md → M4`](../ROADMAP.md) |
| **M5 — WorkerBridge/Telegram** | 🟠/🟢 Средний/Низкий | Зависит от статуса Telegram Bot | [`ROADMAP.md → M5`](../ROADMAP.md) |
| **M3 — Coding Standards** | 🟢 Низкий | Analyzers включены | [`ROADMAP.md → M3`](../ROADMAP.md) |
| **M6 — Config switching** | 🟢 Низкий | YAGNI — пока один executor | [`ROADMAP.md → M6`](../ROADMAP.md) |

---

## 2. Архитектурные рекомендации

### 2.1. Сократить число `new FilteredElementCollector` → заменить на `Nice3point.Revit.Extensions`

**Проблема:** 31 ручной вызов `new FilteredElementCollector(...)` по проекту — 6 в `ExportModule`, 23 в `RevitUtils`, 2+ в остальных.

**Риски:**
- `ExportModule` (Tier 3) нарушает правило слоёв (должен идти через `RevitUtils`)
- `RevitUtils` (Tier 2) не использует `Nice3point.Revit.Extensions` (0 из 34 файлов)
- Дублирование логики фильтрации в каждом процессоре/хелпере

**Рекомендация:**
Рефакторинг `RevitUtils` — заменить ручные коллекторы на `Nice3point.Revit.Extensions` (`doc.CollectElements().OfClass<T>()`). **Не добавлять новые ручные хелперы** в `RevitUtils` — это усугубит проблему. Детальный roadmap — в [`CONTRIBUTING.md → Слои зависимостей`](../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

```csharp
// ✅ Правильный паттерн для CanExport (после рефакторинга RevitUtils)
// Вместо:
var collector = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet));
return collector.Any();

// Использовать:
doc.CollectElements().OfClass<ViewSheet>().Any();

// Или, через RevitUtils (если хелпер уже существует):
ViewHelper.HasSheets(doc);
```

### 2.2. Убрать `OpenFolderAfterExport` из headless-режима

**Проблема:** `BimTaskExecutor` (WorkerBridge — серверный режим) создаёт `ExportRequest` через `FromDocument()`, который устанавливает `OpenFolderAfterExport = true`. Это открывает Explorer на сервере.

**Рекомендация:** `BimTaskExecutor` должен создавать `ExportRequest` с явным `OpenFolderAfterExport = false` при запуске через WorkerBridge. **Не читать из `TaskFile.options`** — это нарушит контракт `BimPluginContract.md`, где `options` помечен как «не читается исполнителем». См. M5.

### 2.3. Immutable DTO уже хорошо, но можно пойти дальше

`ExportResult` и `ExportRequest` теперь immutable (M1). **Рекомендация:** рассмотреть `record` вместо класса для DTO в новом коде:

```csharp
// Для будущих DTO:
public record ExportResult(bool IsSuccess, string Message, TimeSpan Duration, string OutputPath);
```

Но для существующих — не менять (YAGNI — код работает).

---

## 3. Процессные рекомендации

### 3.1. CI/CD через GitHub Actions

**Текущее состояние:** Нет CI. Сборка только локально.

**Рекомендация:** Добавить GitHub Actions workflow для:
- Сборки на `Debug.R23` + `Debug.R25` на каждый push
- Проверки `warning-as-error` (после M3)
- Заливки `.addin` как артефакта

**Минимальный `.github/workflows/build.yml` (3 платформы: R19 + R23 + R26):**
```yaml
name: Build RevitBIMFusion
on: [push, pull_request]
jobs:
  build:
    runs-on: windows-latest
    strategy:
      matrix:
        config: [Debug.R19, Debug.R23, Debug.R26]
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 8.0.x
      - run: dotnet build -c ${{ matrix.config }}
```

> `windows-latest` содержит .NET Framework 4.7+ SDK по умолчанию — отдельный SDK для net48/net47 не нужен. `dotnet-version: 8.0.x` достаточно для всех конфигураций.

### 3.2. Версионирование

**Текущее состояние:** `v0.4`. Semantic Versioning принят, но в коде нет `AssemblyVersion` / `FileVersion`.

**Рекомендация:** Добавить `Directory.Build.props`:
```xml
<PropertyGroup>
  <VersionPrefix>0.4.0</VersionPrefix>
  <FileVersion>0.4.0.0</FileVersion>
</PropertyGroup>
```

### 3.3. Чистка старых `obj` / `bin` дубликатов

**Проблема:** В сборке видны предупреждения `MSB4011` — повторный импорт `.targets` из-за дублирующихся файлов в `obj/` (копия с компьютера TP-PC52).

**Рекомендация:** `dotnet clean` + удаление дублирующихся файлов вручную.

---

## 4. Производительность

> Общие паттерны оптимизации для больших Revit-моделей — [`Docs/Performance.md`](Performance.md).

### 4.1. `CanExport()` в `NwcExportProcessor`

После M0.1 `get_Geometry()` заменён на `e.Category != null`. **Проверка:** `collector.Any()` остановится на первом же элементе с категорией — это быстро.

**Но:** на пустом документе (0 элементов) всё равно будет полный проход по пустому коллектору. Это безопасно.

### 4.2. Hot loop в `DwgExportProcessor`

`ExportSheetsToDwg` теперь без `Thread.Sleep(100)` — фриз Revit убран. `logger.LogDebug` per-sheet — допустимо, т.к. `Debug` уровень обычно отключён в production.

### 4.3. `StringBuilder` в `SheetModelHelper`

```csharp
StringBuilder builder = new(folderItems.Count());
```
Конструктору передаётся `Count()` как `capacity`. `folderItems` — `string[]` (из `Directory.GetFiles`), у которого есть свойство `Length`. `Count()` — LINQ-метод на `IEnumerable<>`, делает лишний проход. **Рекомендация:** `new StringBuilder(folderItems.Length)` (свойство массива, без LINQ).

---

## 5. Сводка текущих рисков

| Риск | Severity | Статус | Кому мешает |
|------|----------|--------|-------------|
| Нет CI/CD — сборка только локально | 🔴 **High** | Не выделен в milestone | Все разработчики |
| Нет логов на production | 🟠 Medium | M4 вторым приоритетом | Поддержка |
| `CanExport` молча отказывает | 🟠 Medium | M2 первым приоритетом | Пользователи |
| Telegram Bot может рассинхронизироваться | 🟠/🟢 Medium/Low | M5 — conditional | Интеграция |
| `BimTaskExecutor` открывает Explorer на сервере | 🟠 Medium | M5 не начат | Сервер |
| 31 ручной `FilteredElementCollector` не использует Nice3point | 🟡 Low | Документирован | Разработчики |
| Нет тестов (policy) | 🟢 Note | Сознательное решение | — |
| `Microsoft.Extensions.Hosting 9.0.3` на net47 — совместимость не проверена | 🟠 Medium | Не документирован | Разработчики |
| `AssemblyResolveBuffer` в `Application.cs` — пишет, никогда не читается; `OnShutdown` не делает `Log.CloseAndFlush()` | 🟠 Medium | Не документирован → **M0.6** | Все пользователи |
| `AppDomain.AssemblyResolve += OnAssemblyResolve` — никогда не отписывается, потенциальная утечка | 🟠 Medium | Не документирован → **M0.6** | Все пользователи |
| `.addin` манифест не протестирован на всех 5 версиях Revit | 🟡 Low | Не документирован | Пользователи Revit 2019/2024/2026 |
| `Nice3point.Revit.Toolkit` объявлен в `Directory.Packages.props` но не используется | 🟡 Low | Не документирован → **M0.5** | Разработчики |
| `Nice3point.Revit.Api.RevitAPIMacros` — мёртвая зависимость в `Directory.Packages.props` | 🟡 Low | Не документирован → **M0.5** | Разработчики |
| `PolySharp` включён для всех TFM — на net8.0 не нужен | 🟡 Low | Не документирован → **M0.5** | Разработчики |

---

## 6. Оценка соответствия best practices (2026-06-15)

| Категория | Оценка | Ключевое, что осталось |
|-----------|--------|----------------------|
| SOLID | 8/10 | Разделить CanExport/Execute |
| DRY/KISS/YAGNI | 8/10 | 31 ручной FilteredElementCollector |
| .NET Practices | 7/10 | CI/CD, версионирование |
| Revit Practices | 7/10 | Nice3point.Revit.Extensions не используется |
| Dependency Injection | 9/10 | — |
| Code Organization | 9/10 | — |
| Build/Deploy | 6/10 | **CI/CD — главный пробел** |
| Documentation | 9/10 | ADR не ведутся |
| Error Handling | 8/10 | ✅ M5.1 закрыт (try/finally + `WriteSafe` + `ErrorDetails`); `BimTaskExecutor` headless (M2.5 🔴); CanExport ✅ |
| Performance | 7/10 | CA1860/CA1851 (M3); `MinimumLevel.Debug()` пишет всегда (M4) |
| Code Hygiene | 6/10 | Dead NuGet deps (M0.5); `AssemblyResolveBuffer` leak (M0.6) |
| **Итого** | **76/100** | (+2 после закрытия M5.1: 2026-06-16) |

### Топ-7 расхождений с best practices

1. ❌ **Нет CI/CD** — ни один Revit add-in не должен быть без CI
2. ❌ **Nice3point.Revit.Extensions не используется** — платим за пакет, игнорируем API (0 из 34 файлов)
3. ⚠️ **Нет тестов** — сознательное решение, но ручная верификация масштабируется плохо
4. ❌ **~~Нет AssemblyVersion~~** ✅ **Исправлено:** `0.4.0.0` добавлен в `Directory.Build.props`
5. ⚠️ **31 ручной FilteredElementCollector** — задокументированный техдолг (roadmap в CONTRIBUTING.md)
6. ⚠️ **Microsoft.Extensions.Hosting 9.0.3 на net47 — совместимость не проверена** — полагаемся на PolySharp, но end-to-end теста нет
7. ⚠️ **Нет обработчика UnhandledException в Application.cs** — исключение вне dispatched command уронит Revit без лога

### Что делать с этим списком

- **Перед каждым PR** — проверять CI-шаги (локально, пока нет CI/CD)
- **Перед v1.0** — закрыть M0-M6, что автоматически поднимет оценку до ~85/100
- **Раз в квартал** — пересматривать этот список и обновлять оценки

### Задокументированные blind spots (обновлено 2026-06-16)

| Blind spot | Severity | Статус |
|-----------|----------|--------|
| `Microsoft.Extensions.Hosting 9.0.3` на net47 — совместимость не проверена | 🟠 Medium | Не проверялось — полагаемся на PolySharp |
| ~~Нет обработчика `UnhandledException` в `Application.cs`~~ | — | ✅ **Закрыт (ложный blind spot)**: обработчик УЖЕ есть в `LoggingExtensions.HookUnhandledExceptions` → `AppDomain.CurrentDomain.UnhandledException` |
| `AssemblyResolveBuffer` в `Application.cs` — пишет, никогда не читается; `OnShutdown` не делает `Log.CloseAndFlush()` | 🟠 Medium | Не реализовано → **M0.6** |
| `AppDomain.AssemblyResolve += OnAssemblyResolve` — никогда не отписывается, потенциальная утечка | 🟠 Medium | Не реализовано → **M0.6** |
| ~~`WorkerCommandHandler` — `ResultFile` не пишется при exception (`catch` → `return Result.Failed` до `ResultFileWriter.Write`)~~ | — | ✅ **Закрыт 2026-06-16**: `try/finally` в `WorkerCommandHandler.Execute` + `ResultFileWriter.WriteSafe` (fallback на `.error.json`). Manual reproduction — `Docs/WorkerBridge/ERROR_SCENARIOS.md` (6 сценариев) |
| `BimTaskExecutor` — `OpenFolderAfterExport = true` в headless-режиме (откроет Explorer на сервере) | 🔴 High | Не реализовано → **M2.5** (выделен в отдельный milestone) |
| `BimTaskExecutor` — `ResultFile.Status = "done"` magic string; нет `ContractVersion` поля; "Unknown command" вместо "NotImplemented yet" | 🔴 High | Не реализовано → **M5.2** |
| `DispatchedRevitCommand.Execute` — `LogDebug` для start/finish на КАЖДУЮ команду + `MinimumLevel.Debug()` в `LoggingExtensions` (M4 говорит не писать Debug, код пишет) | 🟠 Medium | Не реализовано → **M4** (дополнен) |
| 3× Tier 3 → Tier 0 в `CanExport` (Pdf, Dwg, NwcExportProcessor используют `new FilteredElementCollector` в обход `RevitUtils`/`Nice3point`) | 🟠 Medium | Задокументировано в `CONTRIBUTING.md:632-647` → **M3.5** (выделен) |
| `Debug.Fail`/`Debug.WriteLine` в 5+ helper-классах (`ViewHelper`, `LinkHelper`, `PathHelper`) вместо `ILogger.LogError`. На `Release.R25/R26` исключения не доходят до Serilog-файла → **silent failure** в production | 🔴 **CRITICAL** | Code review 2026-06-16 → **M3.6** |
| Бессмысленный `catch (Exception) { throw; }` в `TransactionHelper.cs:20-23` и `ScheduleHelper.cs:31-35` — маскирует состояние транзакции (был ли `Commit` до исключения) | 🔴 **CRITICAL** | Code review 2026-06-16 → **M3.6** |
| Пустой `catch { }` в `SharedParameterHelper.cs:58-59` (`/* best effort cleanup */`) | 🟠 Medium | Упомянуто в `ExportModule/AGENTS.md` (известный техдолг) → **M3.6** |
| `FilteredElementCollector` без `using` в `ViewHelper.cs:57` (`Get3dView`) — потенциальная утечка `IDisposable` на каждом вызове | 🟠 Medium | Code review 2026-06-16 → **M3.6** |
| String concat в цикле `output += "\n" + ...` в `FailureHandlingService.cs:89` — O(N²) аллокаций на длинных списках failures | 🟢 Low | Code review 2026-06-16 → **M3.6** (performance) |
| Wrapper-методы `OpenFolder` в 3 процессорах без добавленной логики — pure delegate, DRY/SRP violation | 🟢 Low | Code review 2026-06-16 → **M3.6** (YAGNI) |
| `Nice3point.Revit.Toolkit` — объявлен, не используется | 🟡 Low | Мёртвая зависимость → **M0.5** |
| `Nice3point.Revit.Api.RevitAPIMacros` — объявлен, не используется | 🟡 Low | Мёртвая зависимость → **M0.5** |
| `PolySharp` включён для всех TFM — на net8.0 не нужен | 🟡 Low | Сделать условным → **M0.5** |
| R24/R25 опциональны — не проверяются регулярно | 🟡 Low | Риск регрессии на непроверяемых версиях |
| `.addin` манифест не протестирован на всех 5 версиях Revit | 🟡 Low | Проверяется только при реальном развёртывании |

---

## 7. Если бы я начинал проект заново

1. **Оставить** паттерн `DispatchedRevitCommand<THandler>` + DI — оправдал себя.
2. **Использовать** `Nice3point.Revit.Extensions` с первого дня — не писать свои хелперы.
3. **CI/CD с первого коммита** — GitHub Actions на Windows.
4. **Immutable DTO с `record`** — меньше кода, иммутабельность бесплатно.
5. **WorkerBridge — добавить только после спецификации Telegram Bot контракта** (когда контракт ясен). Сейчас он уже существует, и его синхронизация с ботом (M5) — актуальная задача.

---

## 8. История изменений документа

| Дата | Изменение |
|------|-----------|
| 2026-06-15 | Создан. Разделы: приоритеты, архитектура, CI/CD, производительность, риски, best practices compliance |
| 2026-06-16 | GitNexus-аудит. Удалён blind spot `Нет UnhandledException` — он уже есть в `LoggingExtensions.HookUnhandledExceptions`. Добавлены: `AssemblyResolveBuffer` (dead-end log), `AppDomain.AssemblyResolve` leak. Dead-dependencies (`Nice3point.Revit.Toolkit`, `RevitAPIMacros`, `PolySharp` на net8.0) — перенесены в **M0.5** roadmap. |
