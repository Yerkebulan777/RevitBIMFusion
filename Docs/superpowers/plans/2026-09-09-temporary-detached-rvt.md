# Temporary Detached RVT Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Перед headless-экспортом сохранять отсоединённый документ под исходным именем в уникальной директории `%TEMP%` и передавать путь этой директории внешнему Worker через `ResultFile` для последующей очистки.

**Architecture:** `ExportWorkerCommand` продолжает проверять fresh-skip по исходному `TaskFile.FilePath`, а только затем создаёт `%TEMP%\RBF-{GUID}` и передаёт путь RVT в `TaskExecutor`. Общая Revit-механика сохранения переносится из `DocumentResaver` в `RevitFileHelper`; `WorkerCommandHandler` добавляет временную директорию к любому результату, включая результат обработки исключения. Внешний Worker удаляет директорию после чтения результата и завершения Revit согласно обновлённому XML-контракту.

**Tech Stack:** C#, .NET Framework 4.7/4.8 и .NET 8 Windows, Autodesk Revit API 2019–2026, LINQ to XML, XSD, xUnit.

## Global Constraints

- Следовать `STYLEGUIDE.md`: Clear → simple → efficient.
- Все изменения обязаны собираться в `Debug.R19`, `Debug.R23` и `Debug.R26`.
- Перед изменением каждого существующего символа выполнить GitNexus `impact({ target, direction: "upstream", repo: "RevitBIMFusion" })` и сообщить радиус влияния; при HIGH или CRITICAL остановиться и предупредить пользователя.
- Перед каждым коммитом выполнить GitNexus `detect_changes({ scope: "staged", repo: "RevitBIMFusion" })`.
- Не включать в коммиты существующее пользовательское удаление `Docs/adr/0001-keep-face-pick-overhang-split.md`.
- Fresh-skip всегда сравнивает результат с датой изменения исходного RVT из `TaskFile.FilePath`; временная копия не участвует.
- Временный RVT сохраняется как `%TEMP%\RBF-{GUID}\{точное имя исходного файла}.rvt`.
- Сохранение использует `OverwriteExistingFile = true`, `Compact = true`, `MaximumBackups = 25` и `SaveAsCentral` только для workshared-модели.
- Интерактивный экспорт и алгоритмы процессоров PDF/DWG/NWC/IFC/DATA не изменяются.
- `temporaryDirectoryPath` отсутствует при fresh-skip и до выделения временной директории.
- Worker очищает директорию только после проверки абсолютного пути, нахождения пути внутри `%TEMP%` и наличия указанного исходного RVT; отказ удаления повторяется несколько раз с паузой 30 секунд и не меняет статус задания.

---

## File Structure

- `WorkerBridge/Core/Contracts.cs` — новое необязательное поле результата.
- `WorkerBridge/Core/XmlIo.cs` — сериализация `temporaryDirectoryPath`.
- `Docs/ResultFile.schema.xsd` — XML-схема нового необязательного элемента.
- `AutoDimensionModule.Tests/WorkerResultFileWriterTests.cs` — чистые тесты XML-контракта.
- `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` — ссылки на Revit-free файлы WorkerBridge для тестов.
- `RevitUtils/Helpers/RevitFileHelper.cs` — единая Revit-механика сохранения центральной/обычной модели.
- `WorkerBridge/Services/DocumentResaver.cs` — переиспользование общей механики.
- `WorkerBridge/Core/IWorkerCommand.cs` — перенос метаданных временной директории вместе с отложенной командой.
- `WorkerBridge/Commands/ExportWorkerCommand.cs` — создание уникальной директории после fresh-skip.
- `WorkerBridge/Services/TaskExecutor.cs` — SaveAs временного RVT перед экспортом.
- `WorkerBridge/Commands/WorkerCommandHandler.cs` — добавление пути временной директории ко всем результатам.
- `Docs/BimPluginContract.md`, `Docs/Export.md`, `WorkerBridge/AGENTS.md` — синхронизация контракта и алгоритма.

### Task 1: Расширить ResultFile и проверить XML-контракт

**Files:**
- Modify: `WorkerBridge/Core/Contracts.cs:31`
- Modify: `WorkerBridge/Core/XmlIo.cs:140`
- Modify: `Docs/ResultFile.schema.xsd:6`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj:24`
- Create: `AutoDimensionModule.Tests/WorkerResultFileWriterTests.cs`

**Interfaces:**
- Consumes: `ResultFile`, `ResultFileWriter.Write(string resultFilePath, ResultFile result)`.
- Produces: `string? ResultFile.TemporaryDirectoryPath { get; init; }`; XML-элемент `<temporaryDirectoryPath>` перед `<executionTimeMilliseconds>`.

- [ ] **Step 1: Проверить влияние изменяемых символов**

Выполнить GitNexus impact для `ResultFile`, `ResultFileWriter.CreateDocument` и `ResultFileWriter.Write`. Зафиксировать прямых потребителей, процессы и уровень риска в комментарии пользователю. При неоднозначности использовать `file_path` из списка файлов задачи.

- [ ] **Step 2: Подключить чистые WorkerBridge-типы к единственному тестовому проекту**

В `AutoDimensionModule.Tests.csproj` добавить:

```xml
<Compile Include="..\CommonUtils\FileSystem\PathValidator.cs" Link="CommonUtils\PathValidator.cs" />
<Compile Include="..\WorkerBridge\Core\Contracts.cs" Link="WorkerBridge\Contracts.cs" />
<Compile Include="..\WorkerBridge\Core\XmlIo.cs" Link="WorkerBridge\XmlIo.cs" />
```

- [ ] **Step 3: Написать падающие тесты сериализации**

Создать `WorkerResultFileWriterTests.cs`:

```csharp
using System.Xml.Linq;
using WorkerBridge.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class WorkerResultFileWriterTests
{
    [Fact]
    public void WriteIncludesTemporaryDirectoryPath()
    {
        string directory = CreateTemporaryDirectory();
        string resultPath = Path.Combine(directory, "result.xml");
        string temporaryDirectoryPath = Path.Combine(Path.GetTempPath(), $"RBF-{Guid.NewGuid():N}");
        var result = ResultFile.Done("output.pdf") with { TemporaryDirectoryPath = temporaryDirectoryPath };

        try
        {
            ResultFileWriter.Write(resultPath, result);

            XDocument document = XDocument.Load(resultPath);
            Assert.Equal(temporaryDirectoryPath, document.Root?.Element("temporaryDirectoryPath")?.Value);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WriteOmitsTemporaryDirectoryPathWhenNotAllocated()
    {
        string directory = CreateTemporaryDirectory();
        string resultPath = Path.Combine(directory, "result.xml");

        try
        {
            ResultFileWriter.Write(resultPath, ResultFile.Done("output.pdf"));

            XDocument document = XDocument.Load(resultPath);
            Assert.Null(document.Root?.Element("temporaryDirectoryPath"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion.Tests-{Guid.NewGuid():N}");
        return Directory.CreateDirectory(directory).FullName;
    }
}
```

- [ ] **Step 4: Запустить тесты и подтвердить ожидаемое падение**

Run:

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~WorkerResultFileWriterTests
```

Expected: компиляция падает с отсутствующим `ResultFile.TemporaryDirectoryPath`.

- [ ] **Step 5: Добавить поле и сериализацию**

В `ResultFile` после `OutputFiles` добавить:

```csharp
/// <summary>Временная директория headless-экспорта, которую Worker очищает после завершения Revit.</summary>
public string? TemporaryDirectoryPath { get; init; }
```

В `ResultFileWriter.CreateDocument` перед `executionTimeMilliseconds` добавить:

```csharp
AddOptionalElement(root, "temporaryDirectoryPath", result.TemporaryDirectoryPath);
```

В последовательность `ResultFile.schema.xsd` перед `executionTimeMilliseconds` добавить:

```xml
<xs:element name="temporaryDirectoryPath" type="xs:string" minOccurs="0">
  <xs:annotation>
    <xs:documentation>Temporary export directory that Worker removes after the Revit process exits.</xs:documentation>
  </xs:annotation>
</xs:element>
```

- [ ] **Step 6: Запустить тесты XML-контракта**

Run:

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~WorkerResultFileWriterTests
```

Expected: 2 tests passed.

- [ ] **Step 7: Проверить и закоммитить контракт результата**

Добавить в индекс только пять файлов задачи. Выполнить `git diff --cached --check`, GitNexus `detect_changes({ scope: "staged", repo: "RevitBIMFusion" })`, затем:

```powershell
git commit -m "feat: expose temporary export directory in result"
```

### Task 2: Вынести общую механику SaveAs в RevitUtils

**Files:**
- Modify: `RevitUtils/Helpers/RevitFileHelper.cs:8`
- Modify: `WorkerBridge/Services/DocumentResaver.cs:16`

**Interfaces:**
- Consumes: `Document`, `ModelPath`, `Document.IsWorkshared`, Revit `SaveAsOptions`.
- Produces: `RevitFileHelper.SaveAs(Document document, ModelPath modelPath)`; единые опции сохранения для RESAVE и временного headless-RVT.

- [ ] **Step 1: Проверить влияние изменяемых символов**

Выполнить GitNexus impact для `RevitFileHelper`, `DocumentResaver.Resave`, `DocumentResaver.SaveCentral` и `DocumentResaver.CreateCentralSaveOptions`. Сообщить прямых потребителей, процессы и риск до редактирования.

- [ ] **Step 2: Добавить общий метод сохранения**

В `RevitFileHelper` добавить публичный метод:

```csharp
/// <summary>Сохраняет документ со сжатием и создаёт центральную модель при совместной работе.</summary>
public static void SaveAs(Document document, ModelPath modelPath)
{
    bool isWorkshared = document.IsWorkshared;

    try
    {
        using var options = new SaveAsOptions
        {
            OverwriteExistingFile = true,
            Compact = true,
            MaximumBackups = 25,
        };
        using WorksharingSaveAsOptions? worksharingOptions = isWorkshared
            ? new WorksharingSaveAsOptions { SaveAsCentral = true }
            : null;

        if (worksharingOptions is not null)
        {
            options.SetWorksharingOptions(worksharingOptions);
        }

        document.SaveAs(modelPath, options);
    }
    catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
    {
        throw new IOException($"Не удалось сохранить модель (workshared={isWorkshared})", ex);
    }
}
```

- [ ] **Step 3: Перевести DocumentResaver на общий метод**

В `DocumentResaver.Resave` заменить вызов локального `SaveCentral`:

```csharp
RevitFileHelper.SaveAs(document, modelPath);
```

Удалить приватные `SaveCentral` и `CreateCentralSaveOptions`; дополнительную обёртку не создавать.

- [ ] **Step 4: Собрать рабочую конфигурацию**

Run:

```powershell
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"
```

Expected: build succeeded, 0 errors.

- [ ] **Step 5: Проверить и закоммитить общую механику SaveAs**

Добавить в индекс только два файла задачи. Выполнить `git diff --cached --check`, GitNexus `detect_changes({ scope: "staged", repo: "RevitBIMFusion" })`, затем:

```powershell
git commit -m "refactor: share Revit document save options"
```

### Task 3: Сохранить временный RVT и прикрепить путь к любому результату

**Files:**
- Modify: `WorkerBridge/Core/IWorkerCommand.cs:21`
- Modify: `WorkerBridge/Commands/ExportWorkerCommand.cs:12`
- Modify: `WorkerBridge/Services/TaskExecutor.cs:15`
- Modify: `WorkerBridge/Commands/WorkerCommandHandler.cs:14`

**Interfaces:**
- Consumes: `DirectoryLocator.CreateTempDirectory()`, `RevitFileHelper.SaveAs(Document document, ModelPath modelPath)`, исходный `TaskFile.FilePath`.
- Produces: `PreparedWorkerCommand(string ModelName, Func<ResultFile> Run, string? TemporaryDirectoryPath = null)`; `TaskExecutor.Execute(UIApplication application, TaskFile task, ExportRequest request, string temporaryRevitFilePath)`.

- [ ] **Step 1: Проверить влияние изменяемых символов**

Выполнить GitNexus impact для `PreparedWorkerCommand`, `ExportWorkerCommand.Prepare`, `TaskExecutor.Execute` и `WorkerCommandHandler.Execute`. Сообщить прямых потребителей, затронутые процессы и риск до редактирования.

- [ ] **Step 2: Расширить метаданные подготовленной команды**

Изменить record в `IWorkerCommand.cs`:

```csharp
/// <summary>Разобранная команда: имя модели известно до выполнения, само выполнение отложено.</summary>
public sealed record PreparedWorkerCommand(string ModelName, Func<ResultFile> Run, string? TemporaryDirectoryPath = null);
```

Не менять `ResaveWorkerCommand`: необязательный аргумент сохранит `TemporaryDirectoryPath = null`.

- [ ] **Step 3: Создавать временную директорию только после fresh-skip**

В конце `ExportWorkerCommand.Prepare`, после существующего раннего возврата fresh-skip, заменить создание команды на:

```csharp
string temporaryDirectoryPath = DirectoryLocator.CreateTempDirectory();
string sourceFileName = Path.GetFileName(task.FilePath);
string temporaryRevitFilePath = Path.Combine(temporaryDirectoryPath, sourceFileName);

return new PreparedWorkerCommand(
    request.RevitFileName,
    () => executor.Execute(application, task, request, temporaryRevitFilePath),
    temporaryDirectoryPath);
```

Добавить `using CommonUtils.FileSystem;`. Проверка `request.IsFreshOutputAvailable(task.FilePath, ...)` должна остаться выше этого блока без изменений — так timestamp временной копии не участвует в актуальности.

- [ ] **Step 4: Сохранить отсоединённый документ перед существующим экспортом**

Расширить сигнатуру `TaskExecutor.Execute` четвёртым параметром `string temporaryRevitFilePath`. После `LinkHelper.ManageDocumentLinks` и до `ExecuteExport` добавить:

```csharp
ModelPath temporaryModelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(temporaryRevitFilePath);
RevitFileHelper.SaveAs(uidoc.Document, temporaryModelPath);
logger.LogInformation("Detached Revit file saved: {Path}", PathNormalizer.SanitizeForLog(temporaryRevitFilePath));
```

Существующий вызов `ExecuteExport(uidoc, task.FilePath, request, linkWarnings)` оставить неизменным: исходный путь продолжает использоваться в ошибках и ResultFile, а `request` продолжает хранить базовый каталог и имя из исходника.

- [ ] **Step 5: Добавить временную директорию к успеху и ошибке**

В `WorkerCommandHandler.Execute` объявить подготовленную команду перед `try`:

```csharp
PreparedWorkerCommand? prepared = null;
```

Внутри `try` присваивать существующий результат этой переменной без повторного объявления:

```csharp
prepared = command?.Prepare(application, task);
```

После `executionTimer.Stop()` сформировать итоговую копию результата:

```csharp
resultFile = resultFile with
{
    ExecutionTimeMilliseconds = executionTimer.ElapsedMilliseconds,
    TemporaryDirectoryPath = prepared?.TemporaryDirectoryPath,
};
```

Это сохраняет путь при исключении из открытия, SaveAs, управления связями или экспорта. При unsupported-команде, RESAVE и fresh-skip значение остаётся `null`.

- [ ] **Step 6: Запустить целевые тесты и рабочую сборку**

Run:

```powershell
dotnet test AutoDimensionModule.Tests --filter "FullyQualifiedName~WorkerResultFileWriterTests|FullyQualifiedName~OutputFreshnessTests"
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"
```

Expected: все выбранные тесты проходят; build succeeded, 0 errors.

- [ ] **Step 7: Проверить и закоммитить headless-конвейер**

Добавить в индекс только четыре файла задачи. Выполнить `git diff --cached --check`, GitNexus `detect_changes({ scope: "staged", repo: "RevitBIMFusion" })`, затем:

```powershell
git commit -m "feat: save detached model before worker export"
```

### Task 4: Синхронизировать контракт и эксплуатационную документацию

**Files:**
- Modify: `Docs/BimPluginContract.md:34`
- Modify: `Docs/Export.md:11`
- Modify: `WorkerBridge/AGENTS.md:7`

**Interfaces:**
- Consumes: утверждённая спецификация `Docs/superpowers/specs/2026-09-09-temporary-detached-rvt-design.md`.
- Produces: однозначный контракт создания и очистки временной директории между RevitBIMFusion и внешним Worker.

- [ ] **Step 1: Обновить таблицу ResultFile и пример XML**

В `Docs/BimPluginContract.md` добавить в пример результата:

```xml
<temporaryDirectoryPath>C:\Users\worker\AppData\Local\Temp\RBF-0123456789abcdef0123456789abcdef</temporaryDirectoryPath>
```

В таблицу полей добавить:

```markdown
| `temporaryDirectoryPath` | Необязательная уникальная директория временного RVT; отсутствует при fresh-skip, RESAVE и ошибке до её выделения |
```

- [ ] **Step 2: Зафиксировать обязательный порядок очистки Worker**

В раздел завершения `Docs/BimPluginContract.md` добавить последовательность:

```markdown
- Worker читает `ResultFile` и сохраняет `temporaryDirectoryPath` до завершения Revit.
- После завершения процесса Revit Worker проверяет, что путь абсолютный, находится внутри текущего `%TEMP%`, а внутри существует RVT с именем из `TaskFile.filePath`.
- Только после этих проверок Worker рекурсивно удаляет всю временную директорию.
- При отказе удаления Worker тихо повторяет попытку несколько раз с паузой 30 секунд. Результат задания не изменяется.
```

Также явно указать, что `RBF-{GUID}` изолирует параллельные одноимённые модели.

- [ ] **Step 3: Обновить алгоритм экспорта**

В `Docs/Export.md` заменить headless-поток на:

```markdown
Audit/Detach → SaveAs `%TEMP%\RBF-{GUID}\{исходное имя}.rvt` → экспорт → ResultFile с `temporaryDirectoryPath` → завершение Revit → очистка Worker.
```

Добавить инвариант: fresh-skip сравнивает итоговые файлы только с датой исходного `TaskFile.filePath`; временный RVT не участвует.

- [ ] **Step 4: Обновить руководство WorkerBridge**

В `WorkerBridge/AGENTS.md` описать новую ответственность `TaskExecutor`, поле подготовленной команды и внешний cleanup. Не дублировать всю XSD-схему; сослаться на `Docs/BimPluginContract.md`.

- [ ] **Step 5: Проверить и закоммитить документацию**

Run:

```powershell
git diff --check
```

Добавить в индекс только три файла задачи. Выполнить GitNexus `detect_changes({ scope: "staged", repo: "RevitBIMFusion" })`, затем:

```powershell
git commit -m "docs: define worker cleanup of temporary models"
```

### Task 5: Полная проверка перед передачей

**Files:**
- Verify only: все файлы Tasks 1–4.

**Interfaces:**
- Consumes: завершённые изменения контракта, SaveAs и headless-конвейера.
- Produces: подтверждённая совместимость Revit 2019/2023/2026 и отчёт об области изменений.

- [ ] **Step 1: Проверить форматирование**

Run:

```powershell
dotnet format --verify-no-changes
```

Expected: exit code 0, форматирование не требуется.

- [ ] **Step 2: Запустить полный набор чистых тестов**

Run:

```powershell
dotnet test AutoDimensionModule.Tests
```

Expected: все тесты passed, 0 failed.

- [ ] **Step 3: Собрать все поддерживаемые конфигурации**

Run:

```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

Expected: каждая сборка завершается с 0 errors.

- [ ] **Step 4: Проверить итоговую область изменений**

Выполнить:

```powershell
git status --short
git log -6 --oneline
```

Затем GitNexus `detect_changes({ scope: "compare", base_ref: "c6174c71", repo: "RevitBIMFusion" })`. Ожидаются только ResultFile/XML, общая SaveAs-механика, headless Worker-поток и документация. Удаление `Docs/adr/0001-keep-face-pick-overhang-split.md` должно оставаться отдельным пользовательским изменением.

- [ ] **Step 5: Провести ручную проверку Worker в Revit 2023**

Проверить успешный экспорт, ошибку после создания временной директории, fresh-skip и два параллельных одноимённых RVT. Для каждого фактического экспорта убедиться, что:

```text
%TEMP%\RBF-{GUID}\{исходное имя}.rvt
```

существует до завершения Revit, `ResultFile` содержит тот же `temporaryDirectoryPath`, а внешний Worker удаляет директорию после завершения процесса. Для fresh-skip элемент отсутствует, и временная директория не создаётся.
