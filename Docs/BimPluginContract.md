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

| Поле             | Тип     | Обяз. | Описание                                                                 |
| ---------------- | ------- | :---: | ------------------------------------------------------------------------ |
| `commandId`      | int     |  нет  | Идентификатор корреляции для оркестратора; воркер не читает              |
| `commandText`    | string  |  да   | Команда: `PDF`, `DWG`, `NWC`, `IFC`, `DATA`, `RESAVE` (регистр не важен) |
| `filePath`       | string  |  да   | Абсолютный путь к исходному `.rvt`                                       |
| `resultFilePath` | string  |  да   | Целевой абсолютный путь для записи ResultFile                            |
| `options`        | element |  нет  | Зарезервировано; воркер не читает                                        |

`filePath` и `resultFilePath` должны быть абсолютными: относительные пути воркер отвергает (`InvalidDataException`).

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

| Поле                        | Описание                                                                                                         |
| --------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| `status`                    | Статус выполнения: `done`, `failed`, `cancelled`                                                                 |
| `errorMessage`              | Пользовательское сообщение об ошибке: `{полный путь к .rvt}: {причина}`                                          |
| `warningMessage`            | Предупреждение при статусе `done` (например, удалены недействительные связи)                                     |
| `errorDetails`              | Трассировка стека исключения                                                                                     |
| `outputFiles`               | Строка пути: файл (PDF, NWC, IFC, DATA), папка (DWG) или путь к `.rvt` (RESAVE)                                  |
| `temporaryDirectoryPath`    | Необязательная уникальная директория временного RVT; отсутствует при fresh-skip, RESAVE и ошибке до её выделения |
| `executionTimeMilliseconds` | Время выполнения команды в миллисекундах                                                                         |

**Критично для `RESAVE`:** `temporaryDirectoryPath` всегда отсутствует (`null` в модели результата). Пустой XML-элемент не записывается, потому что команда пересохраняет исходный RVT по `TaskFile.filePath` и не создаёт временную директорию.

---

## Протокол запуска и завершения (Headless Handoff)

1. **Запуск процесса Revit:**
   ```cmd
   Revit.exe /language RUS
   set REVITBIMFUSION_TASK_FILE=C:\Tasks\task_42.xml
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

| Команда                                | Назначение                          | Особенности                                                                                                     |
| -------------------------------------- | ----------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| `PDF` / `DWG` / `NWC` / `IFC` / `DATA` | Экспорт формата                     | Fresh skip ≤ 30 дней; `DATA` `outputFiles` = `.md`                                                              |
| `RESAVE`                               | Audit/detach + сжатие по `filePath` | Без fresh-skip; `temporaryDirectoryPath` нет; `Compact`, `MaximumBackups = 25`, `SaveAsCentral` если workshared |
