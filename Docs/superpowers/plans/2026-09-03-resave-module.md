# ResaveModule (команда `RESAVE`) — план проектирования

> **Статус: реализовано.** Команда `RESAVE` работает через диспатч `IWorkerCommand`.
> Все тикеты закрыты. Осталась ручная проверка в Revit 2023 (см. Verification в design).
>
> **Design:** `Docs/superpowers/specs/2026-09-03-resave-module-design.md`

**Goal:** команда `RESAVE` в Worker: открыть `.rvt` с Audit + Detach, пересохранить как новый
Workshared Central (Compact) под исходным именем файла (без суффикса `_отсоединено`), вернуть ResultFile.

**Tech Stack:** C#, Revit API 2019–2026 (net47 / net48 / net8.0-windows), `WorkerBridge`,
`RevitUtils`, `CommonUtils`, structured `ILogger<T>`.

## Destination

В destination входят:

- Реализация `RESAVE` (классы, лог) и её регистрация в `AppServices`.
- Диспатч `commandText = "RESAVE"` в `WorkerBridge` / `AppServices`.
- Дельта контракта: `Docs/BimPluginContract.md` + XSD (`TaskFile.schema.xsd`, `ResultFile.schema.xsd`).

## Notes

- `commandText` нового слота: `RESAVE` — **не** значение `ExportType`, отдельный тип/диспатч.
- `WorkerBridge.TaskExecutor` сейчас жёстко завязан на `ExportCoordinator` — требуется развязка.
- Суффикс detach `_отсоединено` формируется в `FilePathHelper`; результат сохраняется под исходным именем.
- Revit SaveAs: `Document.SaveAs(ModelPath, SaveAsOptions)`; compact — через worksharing-опции.
- Telegram-бот находится в другом репозитории; здесь фиксируется только контракт.

## Ticket status

| # | Тикет | Type | Status | Blocked by |
|---|-------|------|--------|------------|
| 01 | Архитектура диспатча RESAVE | grilling | **resolved** | — |
| 02 | Revit SaveAs API (Central + Compact) | research | **resolved** | — |
| 03 | Fresh-skip для RESAVE | grilling | **resolved** | — |
| 04 | Дельта контракта + XSD | task | **resolved** | 01, 03 |
| 05 | Спецификация модуля (структура + AGENTS.md) | task | **resolved** | 01, 02, 03, 04 |

## Decisions so far

- **01** — вариант B: интерфейс `IWorkerCommand`, диспатч по строке `commandText` в `AppServices`;
  `WorkerBridge` не зависит от конкретных модулей.
- **02** — `SaveAsOptions { OverwriteExistingFile = true, Compact = true }` +
  `SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true })` только при
  `document.IsWorkshared`. Ожидание перед `SaveAs` не нужно: `OpenDocumentFile` синхронный.
  `Regenerate()` из решения 01 **не применяется** — он требует открытой транзакции и изменил бы модель.
- **03** — без fresh-skip: `RESAVE` выполняется всегда; `outputFiles` = исходный путь к `.rvt`.
- **04** — правок XSD не требуется: `commandText` уже `xs:string`, новых полей `ResultFile` нет.
  Изменения только в `BimPluginContract.md` (строка `RESAVE | supported`, §RESAVE, оговорка про fresh-skip).
- **05** — отдельный csproj не заводился: команда — 2 файла headless-glue, живёт в `WorkerBridge`
  рядом с `ExportWorkerCommand`. Seam `IWorkerCommand` сохранён, поэтому вынести её в отдельный
  модуль позже можно без правок `WorkerCommandHandler`.

## Реализация

| Файл | Роль |
|------|------|
| `WorkerBridge/Core/IWorkerCommand.cs` | Seam: `CommandText` + `Prepare` → `PreparedWorkerCommand(ModelName, Run)` |
| `WorkerBridge/Commands/WorkerCommandHandler.cs` | Резолв команды по `commandText`, `Unsupported command.` при промахе |
| `WorkerBridge/Commands/ExportWorkerCommand.cs` | PDF/DWG/NWC/IFC/DATA: fresh-skip + `TaskExecutor` |
| `WorkerBridge/Commands/ResaveWorkerCommand.cs` | `RESAVE`: без fresh-skip |
| `WorkerBridge/Services/DocumentResaver.cs` | Open detached + `SaveAs` central compact |
| `RevitUtils/Helpers/RevitFileHelper.cs` | `CreateAuditDetachOptions()` — общие OpenOptions |
| `RevitBIMFusion/Infrastructure/AppServices.cs` | Регистрация шести `IWorkerCommand` |

## Not yet specified

Нет — все вопросы закрыты.

## Out of scope

- Ribbon-кнопка для `RESAVE` (модуль Worker-only).
- Telegram-бот / CommandPreparer.
- Крупный рефакторинг `WorkerBridge` (разделение на два проекта).

---

## Тикет 01 — Архитектура диспатча RESAVE

Type: grilling · Status: **resolved** · Blocked by: —

### Question

Как `WorkerCommandHandler` должен диспатчить команду `RESAVE`?

Сейчас `CheckFreshResult` делает `Enum.TryParse<ExportType>` — неизвестный код → permanent failure.
Варианты расширения:

**A. Расширить `WorkerCommandHandler`** — добавить ветку `else if (commandText == "RESAVE")`
и передать выполнение новому `ResaveExecutor`. `ExportType` не трогать.

**B. Обобщить диспатч** — ввести `IWorkerCommand` / `ICommandExecutor` и зарегистрировать оба
(Export + Resave) в `AppServices`. `WorkerCommandHandler` резолвит по `commandText`.

**C. Отдельный `ExternalEvent` handler** — новый `ResaveEventHandler` параллельно с
`WorkerEventHandler`. Env-переменная одна, диспатч по `commandText` внутри нового handler.

Ключевые вопросы:

- Насколько вероятно появление третьей headless-команды (не экспорт, не resave)? Если высока — вариант B.
- Готовы ли к рефакторингу `WorkerCommandHandler` сейчас или предпочесть минимальную дельту?

### Answer

Вариант **B**: ввести `IWorkerCommand` (или `ICommandExecutor`), зарегистрировать Export + Resave
в `AppServices`, `WorkerCommandHandler` резолвит по строке `commandText`. `WorkerBridge` не знает
о конкретных модулях.

`Regenerate()` вместо `Thread.Sleep(1000)` — sleep в потоке Revit API нежелателен.

---

## Тикет 02 — Revit SaveAs API для Workshared Central + Compact

Type: research · Status: **resolved** · Blocked by: —

### Question

Какой точный API Revit нужен для пересохранения detached-документа как нового workshared central
с компрессией?

Нужно установить:

1. `SaveAsOptions` — `OverwriteExistingFile = true`; нужно ли `MaximumBackups`?
2. `WorksharingSaveAsOptions` — `SaveAsCentral = true`, `Compact = true`; как получить и передать объект?
3. Путь: исходный путь из TaskFile (без суффикса), `ModelPathUtils.ConvertUserVisiblePathToModelPath`.
4. Доступность API во всех TFM: Revit 2019 (net47) / 2023 (net48) / 2025–2026 (net8.0-windows).
5. Нужен ли `document.Regenerate()` или ожидание перед SaveAs, или это излишне?

### Answer

```csharp
var options = new SaveAsOptions { OverwriteExistingFile = true, Compact = true };

if (document.IsWorkshared)
{
    options.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
}

document.SaveAs(modelPath, options);
```

1. `SaveAsOptions.OverwriteExistingFile = true`. `MaximumBackups` не трогаем — менять политику
   бэкапов исходного файла команда не должна.
2. Сжатие — `SaveOptions.Compact` (базовый класс `SaveAsOptions`), не отдельная worksharing-опция.
   `WorksharingSaveAsOptions` нужен только ради `SaveAsCentral`; `OpenWorksetsDefault` не задаём,
   чтобы не менять поведение открытия модели у пользователей.
3. Путь — `ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath)`, тот же объект
   используется и для открытия, и для `SaveAs`.
4. Все три API доступны с Revit 2019 — условная компиляция не нужна.
5. Ожидание не нужно: `Application.OpenDocumentFile` синхронный, документ загружен полностью.
   `Regenerate()` из решения 01 **не применяем** — он требует открытой транзакции, то есть
   изменил бы модель ради синхронизации, которая уже гарантирована.

Ограничение: `SaveAsCentral` бросает исключение для модели без общего доступа, поэтому
worksharing-опции ставятся только при `document.IsWorkshared`; single-user файл просто сжимается.

---

## Тикет 03 — Нужен ли fresh-skip для RESAVE?

Type: grilling · Status: **resolved** · Blocked by: —

### Question

`RESAVE` — операция пересохранения, не экспорта. Нет выходного файла в отдельной папке.

**Нужен ли `IsFreshOutputAvailable`-пропуск (skip если файл свежий)?**

- За пропуск: если `.rvt` не менялся с последнего запуска — resave ничего не изменит, зачем тратить время.
- Против: семантика операции «привести файл в порядок» — всегда выполнять. Нет отдельного
  выходного файла для сравнения дат.

Дополнительно: что писать в `ResultFile.outputFiles` при успехе — путь к пересохранённому `.rvt`
или пустую строку?

### Answer

Без fresh-skip: `RESAVE` — операция «привести файл в порядок», выполняется всегда.

`outputFiles` = путь к пересохранённому `.rvt` (исходный `filePath` из TaskFile).

---

## Тикет 04 — Дельта контракта BimPluginContract + XSD

Type: task · Status: **resolved** · Blocked by: 01, 03

### Question

После решения 01 (архитектура диспатча) и 03 (fresh-skip / outputFiles) — зафиксировать точные
изменения контракта:

1. `Docs/BimPluginContract.md` §Команды: добавить строку `RESAVE | supported`.
2. `ResultFile`: нужно ли новое поле или `outputFiles` достаточно для пути к `.rvt`?
3. XSD `TaskFile.schema.xsd` / `ResultFile.schema.xsd`: нужны ли структурные изменения
   или `commandText` расширяется без правки схемы?
4. `options` в TaskFile зарезервирован — нужны ли опции для RESAVE (например, `compact=true/false`)?

Результат тикета: точный список строк изменений в обоих документах.

### Answer

1. `Docs/BimPluginContract.md` §Команды — добавлена строка `RESAVE | supported`; описание разбора
   переписано с `Enum.TryParse<ExportType>` на резолв `IWorkerCommand` по `CommandText`
   (`OrdinalIgnoreCase`). Добавлен подраздел «RESAVE» (семантика, отсутствие fresh-skip,
   `outputFiles`, неиспользуемые `options`).
2. Новых полей `ResultFile` не нужно: `outputFiles` — одна строка, в неё пишется исходный
   `.rvt`. Уточнены таблицы `commandText` (добавлен `RESAVE`) и `outputFiles`, а также оговорка
   «Fresh skip … Не применяется к `RESAVE`».
3. XSD **не меняются**: `commandText` уже `xs:string` без перечисления значений, структура
   `ResultFile` не расширяется.
4. `options` для RESAVE не вводятся. Сжатие — часть смысла команды, а не переключатель:
   `compact=false` превратил бы `RESAVE` в «просто пересохранить» и потребовал бы второй
   ветки поведения без запроса на неё.

---

## Тикет 05 — Структура реализации RESAVE

Type: task · Status: **resolved** · Blocked by: 01, 02, 03, 04

### Question

Написать финальную спецификацию — достаточную для реализации без дополнительных вопросов.

Включает:

- Имена файлов/классов (`ResaveCoordinator`, `ResaveExecutor`, …).
- Flow: TaskFile → диспатч → open (Audit, Detach) → SaveAs Central Compact → ResultFile.
- Формат лога.
- Зависимости и место в `AppServices.Initialize()`.
- Конфигурации сборки `Debug.R19`…`Release.R26` (net47 / net48 / net8.0-windows).

### Answer

**Отдельный csproj не заводится.** `RESAVE` — это ~70 строк headless-glue поверх Revit API,
а не предметный модуль уровня `AutoDimensionModule`. Он симметричен `ExportWorkerCommand` и живёт
в `WorkerBridge` рядом с ним; отдельный проект дал бы новую единицу сборки во всех десяти
конфигурациях ради двух файлов. Seam `IWorkerCommand` при этом сохранён: если команда обрастёт
предметной логикой, её переносят в отдельный модуль без правок `WorkerCommandHandler`.

Классы (`ResaveCoordinator` / `ResaveExecutor` из вопроса не нужны — координировать нечего):

| Класс | Файл | Роль |
|-------|------|------|
| `ResaveWorkerCommand` | `WorkerBridge/Commands/ResaveWorkerCommand.cs` | `CommandText = "RESAVE"`, имя модели для лога, отложенный запуск |
| `DocumentResaver` | `WorkerBridge/Services/DocumentResaver.cs` | Открытие detached + `SaveAs` central compact |

Flow: `TaskFile` → `WorkerCommandHandler.PrepareCommand` → `ResaveWorkerCommand.Prepare`
(имя модели = `filePath` без расширения и без суффикса `_{пользователь}`) → `LogManager.Initialize`
→ `DocumentResaver.Resave` → `Application.OpenDocumentFile(modelPath, RevitFileHelper.CreateAuditDetachOptions())`
→ `document.SaveAs(modelPath, …)` → `ResultFile.Done(filePath)` → запись ResultFile → kill Revit.

Лог — общий механизм `LogManager`: `Logs/RESAVE/{RevitFileName} RESAVE.log`. Записи
`DocumentResaver`: открытие (с признаком `workshared`) и завершение; пути через
`PathNormalizer.SanitizeForLog`. Диалоги Revit гасит `RevitDialogMonitor`, как и в экспорте.

Регистрация — `AppServices.Initialize()`, блок «4. Команды WorkerBridge»: массив `IWorkerCommand[]`
из пяти `ExportWorkerCommand` и одного `ResaveWorkerCommand`; массив передаётся
в `WorkerCommandHandler`. Новых зависимостей проектов и правок `.sln` не потребовалось —
`WorkerBridge` уже ссылается на `RevitUtils` и `CommonUtils`, так что все конфигурации
`Debug.R19`…`Release.R26` покрыты автоматически.
