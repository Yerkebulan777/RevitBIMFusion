# Рекомендации по проекту

> Актуально на: 2026-06-17 | Версия: v0.x

Этот документ фиксирует текущие инженерные рекомендации. Закрытые этапы не
дублируются здесь как задачи; актуальный backlog находится в [`ROADMAP.md`](../ROADMAP.md).

---

## 1. Главные приоритеты

| Приоритет | Рекомендация | Почему |
|-----------|--------------|--------|
| 1 | Синхронизировать WorkerBridge-контракт с TelegramBot | Несовпадение DTO/schema/retry semantics приведёт к таймаутам и ложным retry |
| 2 | Усилить input validation | `TaskFile`, пути и `.rvt` файл приходят извне и должны считаться недоверенными |
| 3 | Формализовать PR/issue process | Перед `v1.0` нужны воспроизводимые проверки, шаблоны и владельцы зон |
| 4 | Продолжить модернизацию `RevitUtils` | Ручной Revit API boilerplate нужно постепенно заменять на `Nice3point.Revit.Extensions` |
| 5 | Добавить observability для headless WorkerBridge | Без UI диагностика должна идти через structured logs, correlation id и метрики |

---

## 2. Что уже принято как базовая архитектура

- `RevitCommand<THandler>` + `ICommandHandler` остаётся основным command pattern.
- DI-регистрация явная: `XxxModule.RegisterServices(IServiceCollection)`.
- `ExportModule` экспортирует PDF/DWG/NWC через отдельные кнопки.
- PDF работает через `PrinterPdfProcessor`, виртуальный принтер и iTextSharp merge; старый `PdfExportProcessor` удалён.
- WorkerBridge использует `TaskFile`/`ResultFile` JSON-контракт и atomic write.
- JSON Schema уже лежат в `Docs/TaskFile.schema.json` и `Docs/ResultFile.schema.json`.
- `WorkerBridge.ExecutorType` выбирает `Production` или `Mock` executor через `RevitBIMFusion/appsettings.json`.
- CI build matrix должна покрывать `Debug.R19`, `Debug.R23`, `Debug.R26`.

---

## 3. Архитектурные рекомендации

### 3.1. Revit API access

`ExportModule`, host и будущие feature modules не должны копировать низкоуровневые
паттерны `FilteredElementCollector`, `LookupParameter`, `UnitUtils.*`, `Transaction`
без необходимости. Если сценарий повторяется или нужен за пределами одного класса,
вносите helper в `RevitUtils`.

Внутри `RevitUtils` сначала проверяйте `Nice3point.Revit.Extensions`. Если библиотека
уже даёт безопасный API (`FindParameter`, `ToElement<T>`, `CollectElements()`,
`ToMillimeters()`), используйте его вместо ручной обвязки.

### 3.2. WorkerBridge options

`TaskFile.options` должен оставаться whitelist-контрактом, а не свободным конфигом
для всего AddIn. Сейчас поддержаны `continueOnError` и `openFolder`, PDF-related
ключи логируются как follow-up. Перед расширением списка обновляйте:

- `Docs/BimPluginContract.md`
- `Docs/TaskFile.schema.json`
- TelegramBot DTO/schema
- `ROADMAP.md`, если изменение создаёт новый backlog

### 3.3. Headless defaults

WorkerBridge должен быть безопасен для сервера:

- `openFolder` по умолчанию `false`
- ошибки возвращаются через `ResultFile`, а не через UI
- долгие операции не блокируют без прогресса или диагностики
- логи содержат `commandId` / correlation context

### 3.4. Per-execution context: выносите «сквозные» переменные в поля класса

**Проблема.** В процессорах/пайплайнах часто появляются переменные, которые
**инициализируются один раз** в точке входа (`Execute` / `ExportCore` / ...)
и затем **прокидываются через 3–5 private-методов** подряд, потому что каждый
помощник «в глубине» нуждается в них. Типичные примеры:

- `Document doc` — передан в `Execute` из Revit API
- `string revitFileName` — из `ExportRequest`
- `string tempDir` — `Path.GetTempPath()` или аналог
- `PrintManager printManager` — конфигурируется один раз, используется в N хелперах
- `ErrorCollector errors` и `List<...> printed` — аккумуляторы результатов
  пайплайна

Когда такие переменные становятся параметрами **всех** методов цепочки,
сигнатуры превращаются в шум:

```csharp
// АНТИПАТТЕРН: одно и то же значение течёт через 4 метода
PrintAllGroups(doc, printManager, groups, revitFileName, errors, printed);
PrintGroupSheets(doc, printManager, group, revitFileName, tempDir, errors, printed);
TryPrintSheet(doc, sheet, revitFileName, tempDir, printManager, printed);
```

**Рекомендация.** Для processor/command классов, чьё время жизни — одна
команда Revit, вводите **per-execution context** как набор private-полей.
Инициализируйте их в точке входа и читайте напрямую в хелперах.

```csharp
public sealed class PrinterPdfProcessor(...) : SheetProcessorBase(...)
{
    // Per-execution context. Set once in ExportCore and reused by helpers.
    private Document _doc = null!;
    private PrintManager _printManager = null!;
    private string _revitFileName = null!;
    private string _tempDir = null!;
    private ErrorCollector _errors = null!;
    private List<(SheetModel Sheet, string TempFilePath)> _printed = null!;

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets,
        string exportDir, ExportRequest request)
    {
        _doc = doc;
        _printManager = ConfigurePrinter(doc);
        _revitFileName = request.RevitFileName;
        _tempDir = Path.GetTempPath();
        _errors = new ErrorCollector();
        _printed = [];

        // ... helpers читают поля напрямую:
        PrintAllGroups(groups);                      // без 6 параметров
        return FinalizeExport(exportDir, sheets, n); // без request, printed, errors
    }
}
```

**Когда применять.**

- ✅ Значение инициализируется один раз в точке входа и **не меняется** в
  рамках одного вызова команды.
- ✅ Значение читается в 2+ private-хелперах внутри одного класса.
- ✅ Класс живёт ровно столько, сколько выполняется одна команда (processors,
  command handlers, pipeline runners).

**Когда НЕ применять.**

- ❌ Значение меняется между вызовами (например, per-sheet/per-group параметр
  вроде `group.Orientation`) — оставляйте параметром метода, иначе
  замаскируете control flow.
- ❌ Длинные пайплайны, где хочется прокинуть контекст через границы
  классов/модулей — тогда лучше явный `record Context(...)` или DI-сервис.
- ❌ Singleton / long-lived сервисы, которые обрабатывают параллельные
  вызовы — поле общего состояния станет race condition. Используйте
  `Scoped` lifetime или передавайте значения явно.
- ❌ Значение используется только в одном методе — поле не нужно, держите
  локальной переменной.

**Дополнительные правила.**

- Инициализируйте все поля **в одном блоке** в начале `Execute`/`ExportCore` —
  читатель должен видеть «состояние на входе» одним взглядом.
- Для nullable reference types используйте `= null!;` — это явно говорит
  «поле будет присвоено до первого использования, и компилятор не должен
  ругаться».
- Документируйте блок полей XML-комментарием со ссылкой на эту секцию
  (`See Docs/Recommendations.md §3.4`), чтобы новые контрибьюторы понимали
  мотивацию.
- Не делайте поля `static` — это всё per-execution состояние, не shared state.

**Связанные правила.**

- DI-сервисы, зарегистрированные в конструкторе (`logger`, `config`,
  `*Service`), **остаются параметрами** — это инфраструктура, не контекст.
- Входные аргументы метода `Execute`/`ExportCore` (`request`, `sheets`,
  `exportDir`), которые **не прокидываются глубже**, остаются параметрами —
  они означают «вход пайплайна», а не «состояние на весь вызов».

---

## 4. Процессные рекомендации

- Перед PR запускать три сборки: `Debug.R19`, `Debug.R23`, `Debug.R26`.
- Для WorkerBridge-изменений сверять JSON Schema и `BimPluginContract.md`.
- Для изменения публичного поведения обновлять user-facing docs.
- Для закрытия roadmap-задачи удалять её из `ROADMAP.md`, а не оставлять `[x]`.
- Старые audit-документы считать историческими снапшотами, если они явно датированы.

---

## 5. Риски перед v1.0

| Риск | Severity | Где вести |
|------|----------|-----------|
| TelegramBot и AddIn расходятся по DTO/schema | High | `ROADMAP.md` → WorkerBridge contract sync |
| Недоверенный `TaskFile` может указывать неожиданные пути | High | `ROADMAP.md` → Security & input validation |
| Нет installation docs | Medium | `ROADMAP.md` → Process quality |
| Ручной Revit API boilerplate продолжает расти | Medium | `ROADMAP.md` → RevitUtils modernization |
| Headless-диагностика недостаточна | Low | `ROADMAP.md` → Observability |

---

## 6. Рекомендованный порядок PR

1. WorkerBridge schema/DTO sync с TelegramBot.
2. Security validation для task/result paths и размера TaskFile.
3. PR/issue templates + CODEOWNERS + `Docs/INSTALLATION.md`.
4. Небольшие PR по одному helper-файлу в `RevitUtils`.
5. Correlation id и per-sheet metrics для WorkerBridge/export logs.
