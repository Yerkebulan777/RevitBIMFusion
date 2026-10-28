# Контракт BIM-плагинов (WorkerBridge)

Эталон взаимодействия между внешним оркестратором (`TelegramBot.Worker`) и add-in RevitBIMFusion.

Обмен данными происходит через XML-файлы: задание (`TaskFile`) и отчёт о выполнении (`ResultFile`). Путь к заданию передаётся исключительно через переменную окружения процесса `REVITBIMFUSION_TASK_FILE`.

---

## TaskFile (Файл задачи)

Оркестратор создаёт файл задачи перед запуском процесса Revit. Схема: [`TaskFile.schema.xsd`](TaskFile.schema.xsd).

```xml
<taskFile>
  <commandId>42</commandId>
  <commandText>PDF</commandText>
  <filePath>C:/Projects/building.rvt</filePath>
  <resultFilePath>C:/Tasks/result_building_42.xml</resultFilePath>
  <options />
</taskFile>
```

| Поле             | Тип     | Обяз. | Описание                                                                                               |
| ---------------- | ------- | :---: | ------------------------------------------------------------------------------------------------------ |
| `commandId`      | int     |  нет  | Идентификатор корреляции для оркестратора; воркер не читает                                            |
| `commandText`    | string  |  да   | Команда: `PDF`, `DWG`, `NWC`, `IFC`, `DATA`, `RESAVE`, `AUTODIM` (регистр не важен)                    |
| `filePath`       | string  |  да   | Абсолютный путь к исходному `.rvt`                                                                     |
| `resultFilePath` | string  |  да   | Целевой абсолютный путь для записи ResultFile                                                          |
| `options`        | element |  нет  | Для AUTODIM: outputDirectory, replaceForeignDimensions и largestViewOnly; остальные команды игнорируют |

`filePath` и `resultFilePath` должны быть абсолютными: относительные пути воркер отвергает (`InvalidDataException`). Порядок элементов `options` фиксирован схемой: `outputDirectory`, `replaceForeignDimensions`, `largestViewOnly`.

---

## ResultFile (Файл результата)

Add-in атомарно записывает файл результата (`.tmp` → переименование) по пути `resultFilePath`. Схема: [`ResultFile.schema.xsd`](ResultFile.schema.xsd).

```xml
<resultFile>
  <status>done</status>
  <outputFiles>C:/Export/building.pdf</outputFiles>
  <temporaryDirectoryPath>C:/Users/worker/AppData/Local/Temp/RBF-0123456789abcdef0123456789abcdef</temporaryDirectoryPath>
  <executionTimeMilliseconds>1234</executionTimeMilliseconds>
</resultFile>
```

| Поле                        | Описание                                                                                                                  |
| --------------------------- | ------------------------------------------------------------------------------------------------------------------------- |
| `status`                    | Статус выполнения: `done`, `failed`, `cancelled`                                                                          |
| `errorMessage`              | Пользовательское сообщение об ошибке: `{полный путь к .rvt}: {причина}`                                                   |
| `warningMessage`            | Предупреждение при статусе `done` (например, удалены недействительные связи)                                              |
| `errorDetails`              | Трассировка стека исключения                                                                                              |
| `outputFiles`               | Строка пути: файл (PDF, NWC, IFC, DATA), папка (DWG) или путь к `.rvt` (RESAVE); для AUTODIM — папка артефактов           |
| `temporaryDirectoryPath`    | Необязательная уникальная директория временного RVT; отсутствует при fresh-skip, RESAVE, AUTODIM и ошибке до её выделения |
| `executionTimeMilliseconds` | Время выполнения команды в миллисекундах                                                                                  |

**Критично для `RESAVE`:** `temporaryDirectoryPath` всегда отсутствует (`null` в модели результата). Пустой XML-элемент не записывается, потому что команда пересохраняет исходный RVT по `TaskFile.filePath` и не создаёт временную директорию.

---

## Протокол запуска и завершения (Headless Handoff)

1. **Запуск процесса Revit:**
   ```cmd
   set REVITBIMFUSION_TASK_FILE=C:\Tasks\task_42.xml
   Revit.exe /language RUS
   ```
   Оркестратор **обязан** запускать Revit с параметром `/language RUS` (русская локаль API и UI).
2. **Передача управления:**
   - В методе `Application.OnStartup` считывается переменная `REVITBIMFUSION_TASK_FILE`.
   - Если переменная задана, регистрируется `ExternalEvent` для выполнения в свободном контексте Revit (не внутри `Idling`, чтобы не блокировать активацию видов `ActiveView`).
3. **Завершение работы:**
   - После формирования `ResultFile` исходный `TaskFile` удаляется.
   - Вызывается очистка лога (`ShutdownAndDiscardIfClean`).
   - В headless-режиме процесс Revit принудительно закрывается.
   - Worker читает `ResultFile` и сохраняет `temporaryDirectoryPath` до завершения Revit.
   - После завершения Revit Worker проверяет, что путь абсолютный, находится внутри текущего `%TEMP%`, а внутри существует RVT с именем из `TaskFile.filePath`.
   - Только после этих проверок Worker рекурсивно удаляет всю временную директорию.
   - При отказе удаления Worker тихо повторяет попытку несколько раз с паузой 30 секунд; статус задания не изменяется.

Для каждого фактического экспорта add-in создаёт `%TEMP%\RBF-{GUID}` и сохраняет туда отсоединённый документ под точным именем исходного RVT. Уникальный GUID изолирует параллельные задания, в том числе для одноимённых моделей. При fresh-skip временная директория не создаётся.

### Политика завершения процесса (Kill Semantics)

| Режим запуска            | Способ вызова                                     |  Завершение Revit по окончании   |
| ------------------------ | ------------------------------------------------- | :------------------------------: |
| **Headless**             | Переменная `REVITBIMFUSION_TASK_FILE` задана      |   **Да**, процесс закрывается    |
| **Интерактивный Worker** | Выбор TaskFile через файловый диалог в интерфейсе | **Нет**, Revit остаётся открытым |
| **Ribbon EXPORT**        | Нажатие кнопки в ленте                            | **Нет**, Revit остаётся открытым |

---

## Поддерживаемые команды

Алгоритм экспорта, пути и fresh-skip — [`Export.md`](Export.md).

| Команда                                | Назначение                                    | Особенности                                                                                                     |
| -------------------------------------- | --------------------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| `PDF` / `DWG` / `NWC` / `IFC` / `DATA` | Экспорт формата                               | Fresh skip ≤ 30 дней; `DATA` `outputFiles` = `.md`                                                              |
| `RESAVE`                               | Audit/detach + сжатие по `filePath`           | Без fresh-skip; `temporaryDirectoryPath` нет; `Compact`, `MaximumBackups = 25`, `SaveAsCentral` если workshared |
| `AUTODIM`                              | Диагностический прогон всех подходящих планов | Без сохранения RVT и fresh-skip; логи/отчёт, строгий полный Apply; [контракт](#autodim)                         |

## AUTODIM

Диагностический прогон всех подходящих планов через тот же headless handoff. Команда не вызывает Save/SaveAs: исходный RVT остаётся неизменным, результат — папка логов и отчётов. После каждого вида вся его работа, включая размеры, текст, видимость и отладку, откатывается внешней TransactionGroup; следующий вид получает прежнее состояние модели.

```xml
<taskFile>
  <commandText>AUTODIM</commandText>
  <filePath>C:/Projects/building.rvt</filePath>
  <resultFilePath>C:/Runs/run-unique/result.xml</resultFilePath>
  <options>
    <outputDirectory>C:/Runs/run-unique/artifacts</outputDirectory>
    <replaceForeignDimensions>false</replaceForeignDimensions>
    <largestViewOnly>false</largestViewOnly>
  </options>
</taskFile>
```

- `options.outputDirectory` — обязательный абсолютный путь, новая или пустая папка. `replaceForeignDimensions` — XML boolean, необязателен, по умолчанию false. Без разрешения вид с чужими заменяемыми размерами получает failed; свои AUTODIM, locked и Grid-размеры обрабатываются по существующей политике. `largestViewOnly` — XML boolean, необязателен, по умолчанию false: обработать только вид с наибольшим числом элементов, остальные подходящие виды записываются как skipped с их количеством элементов. При равенстве числа элементов выбирается вид с меньшим ElementId. Диагностический режим для длинных моделей.
- Перечень — все ViewPlan, отсортированные по числовому ElementId. Запускаются FloorPlan, не являющиеся шаблонами, с GenLevel, Architectural и Project North; шаблоны и остальные планы записываются как skipped с причиной. Основные и зависимые планы обрабатываются независимо. Ноль подходящих видов — failed.
- Обычная ошибка вида не останавливает остальные. Если невозможно откатить группу или сохранить обязательную диагностику, пакет останавливается: продолжение из неизвестного состояния недопустимо. Оставшиеся виды остаются pending/running в отчёте с fatal error.
- `done` — каждый подходящий вид выполнен полностью (`DimensionResult.IsComplete`). Partial Apply, неполное чтение `TextPosition`/`Value`, отказ записи, неполное создание размера и отклонённые Revit ссылки дают failed. Результат с сохранёнными нужными измерениями, но замечаниями к качеству, тоже неполон: `IsComplete` = false. Успешный для ленты Partial не становится `done` пакета.
- Настройки читаются один раз из текущего общего `Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml`; фактический снимок — `settings.xml` в папке артефактов. Missing/malformed XML или отсутствующие типы H/V не открывают Settings. Общий XML прогон не меняет. `<Analysis Enabled="true" />` явно включает подробный анализ 17; это входной XML-флаг, окно Settings его не сохраняет. Без него обязательная пакетная сводка создаётся всё равно.
- Порядок общего алгоритма: 12 — отбор дублей линий целиком; 13 — удаление дублей граней; 14 — размещение оставшихся линий с фиксированным составом опор; 15 — создание размеров, раскладка и Apply; 16 — фактические рамки; 17 — анализ. Новых команд или полей XML для этого порядка нет.
- После Apply проверяются фактические принятые references, значения сегментов и TextPosition. Нужные измерения сравниваются с набором после 12 и 13 с учётом прямого сохранённого представителя разрешённого геометрического дубля; точные потери R0 логируются отдельно. Потеря нужного измерения или невозможность его подтвердить откатывает весь вид с восстановлением прежних размеров и сохраняет диагностику.
- Ошибка Revit откатывает попытку и возвращается как ошибка. Если нужные измерения сохранены, пересечения текста, дубли сегментов и расхождение прогноза с фактом оставляют интерактивный результат с предупреждением и диагностикой; `IsComplete` остаётся false. D = −1 при хотя бы одном дубле сегмента и +1 при отсутствии дублей; качество с D = −1 не принято. В AUTODIM внешний откат вида выполняется и для такого результата: исходный RVT не сохраняется.
- Сообщение пользователю показывает обработчик ribbon Run. Автоматический Worker возвращает сообщение и пишет диагностику, не открывая диалог AUTODIM; политика распознаваемых диалогов открытия документа остаётся прежней.
- Артефакты: `report.md` (обновляется по видам), `<viewId>.log`, необязательные `<viewId>.analysis.md`, `settings.xml`, `opening.log`; при фатальном сбое — `error.txt`. Логи сохраняются и при полном успехе. Качество/профилирование содержатся в логах и подробном анализе согласно выбранным XML-флагам.
- `outputFiles` — папка артефактов, в том числе при failed после начала прогона. `temporaryDirectoryPath` отсутствует: временный RVT не создаётся и чистить выход как экспортный TEMP нельзя.
- Требуется отдельный headless-процесс без уже открытых документов. Используются audit/detach options и существующий RevitDialogMonitor для распознаваемых диалогов открытия; ссылки не удаляются экспортным LinkHelper. Неизвестный диалог может потребовать timeout. Agent-side UI automation не участвует.

### Скрипт и навык агента

Из корня репозитория:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/run-autodim.ps1
```

`-FilePath` необязателен: при первом запуске скрипт спрашивает путь RVT один раз и запоминает его в `Documents/RevitBIMFusion/run-autodim-path.txt`; следующие прогоны используют запомненный путь автоматически, явный `-FilePath` его меняет. Остальные параметры: `-OutputDirectory` (новая/пустая папка запуска; внутри создаётся artifacts), `-RevitVersion` (2023 по умолчанию), `-RevitPath`, `-ReplaceForeignDimensions`, `-LargestViewOnly` и `-TimeoutSeconds` (1800). Путь RVT и XML формируются через XML API; пробелы, Unicode и специальные символы сохраняются.

Runner создаёт уникальные TaskFile/ResultFile, передаёт env только дочернему Revit с `/language RUS`, ждёт его завершения и проверяет ResultFile по XSD. `request.xml` сохраняет исходный запрос, `runner.json` — PID, пути и SHA256 модели/настроек/развёрнутых DLL. На timeout завершается только созданный процесс; артефакты сохраняются. При выходе без ResultFile или повреждённом результате успешность по exit code Revit не предполагается.

| Exit code | Значение                                                                            |
| --------- | ----------------------------------------------------------------------------------- |
| 0         | Все подходящие виды выполнены полностью, отчёт существует                           |
| 1         | ResultFile failed/cancelled, включая Partial                                        |
| 2         | Ошибка подготовки: пути, XML, deployment или занятая папка результата               |
| 3         | Протокол: нет/повреждён ResultFile, нет отчёта при done, изменились source/settings |
| 124       | Timeout; остановлен только собственный Revit                                        |

Скрипт не собирает add-in, не меняет XML и не делает commit/push. Нужен актуальный deploy хоста для выбранной версии. Навык: [run-autodim](../.agents/skills/run-autodim/SKILL.md). Проверка протокола без Revit: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/test-run-autodim.ps1` (подставной процесс, текущий XML настроек читается без изменений).
