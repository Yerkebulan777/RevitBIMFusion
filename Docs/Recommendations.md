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
