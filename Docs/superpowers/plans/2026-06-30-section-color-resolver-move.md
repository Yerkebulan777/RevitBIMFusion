# SectionColorResolver Move Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Перенести упрощённый `SectionColorResolver` в `CommonUtils` и использовать `DirectoryLocator` для определения папки раздела.

**Architecture:** `CommonUtils.FileSystem.SectionColorResolver` получает базовую папку раздела через `DirectoryLocator.GetBaseDirectory` и проверяет только суффиксы цветных разделов. Старый тип из `RevitUtils` удаляется, а `SheetProcessorBase` вызывает новый тип напрямую.

**Tech Stack:** C#, .NET Framework 4.7/4.8, .NET 8.0-windows, GitNexus.

---

### Task 0: Восстановление контракта ExportCore

**Files:**
- Modify: `ExportModule/Processors/SheetProcessorBase.cs`
- Modify: `ExportModule/Processors/PrinterPdfProcessor.cs`

- [ ] **Step 1: Зафиксировать воспроизводимую ошибку**

Run: `dotnet build -c "Debug.R26"`

Expected: FAIL с `CS0115` и `CS0534`, потому что базовый класс перестал
передавать созданную директорию, а DWG-реализация сохранила старую сигнатуру.

- [ ] **Step 2: Восстановить единый контракт**

`SheetProcessorBase.Execute` снова передаёт `exportDirectory` в `ExportCore`;
абстрактный метод и PDF override снова принимают четвёртый параметр.
DWG-реализация уже соответствует этому контракту.

- [ ] **Step 3: Проверить исправление**

Run: `dotnet build -c "Debug.R26" --no-restore`

Expected: PASS без `CS0115`, `CS0534` и неопределённого `exportDir`.

### Task 1: Исполняемые проверки

**Files:**
- Modify: `CommonUtils.Checks/Program.cs`

- [ ] **Step 1: Обновить существующие проверки и добавить сценарии цвета**

```csharp
using CommonUtils.FileSystem;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

string colorFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_AS\01_RVT\model.rvt";
Equal(@"B:\001_GreenLine Garden\01_PROJECT\III_1_AS", DirectoryLocator.GetBaseDirectory(colorFile));
Equal(true, SectionColorResolver.IsColorEnabled(colorFile));

string monochromeFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_KG\01_RVT\model.rvt";
Equal(false, SectionColorResolver.IsColorEnabled(monochromeFile));
Equal(false, SectionColorResolver.IsColorEnabled(string.Empty));

string fallbackFile = @"D:\Models\Detached\Test.rvt";
Equal(@"D:\Models\Detached", DirectoryLocator.GetBaseDirectory(fallbackFile));
```

- [ ] **Step 2: Убедиться, что проверка пока не компилируется**

Run: `dotnet run --project CommonUtils.Checks/CommonUtils.Checks.csproj`

Expected: FAIL — `CommonUtils.FileSystem.SectionColorResolver` ещё отсутствует.

### Task 2: Перенос и упрощение resolver

**Files:**
- Create: `CommonUtils/FileSystem/SectionColorResolver.cs`
- Delete: `RevitUtils/Helpers/SectionColorResolver.cs`
- Modify: `ExportModule/Processors/SheetProcessorBase.cs`

- [ ] **Step 1: Добавить минимальную реализацию в CommonUtils**

```csharp
namespace CommonUtils.FileSystem;

public static class SectionColorResolver
{
    private static readonly string[] _colorSectionSuffixes =
        ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];

    public static bool IsColorEnabled(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return false;
        }

        string sectionName = new DirectoryInfo(DirectoryLocator.GetBaseDirectory(inputPath)).Name;
        return Array.Exists(
            _colorSectionSuffixes,
            suffix => sectionName.EndsWith($"_{suffix}", StringComparison.OrdinalIgnoreCase));
    }
}
```

- [ ] **Step 2: Удалить старый класс**

Delete: `RevitUtils/Helpers/SectionColorResolver.cs`

- [ ] **Step 3: Перевести потребителя на новый тип**

В `SheetProcessorBase.Execute` заменить вызов:

```csharp
request = request with
{
    IsColorEnabled = CommonUtils.FileSystem.SectionColorResolver.IsColorEnabled(exportDirectory),
};
```

- [ ] **Step 4: Запустить исполняемые проверки**

Run: `dotnet run --project CommonUtils.Checks/CommonUtils.Checks.csproj`

Expected: PASS с кодом завершения 0.

### Task 3: Документация и полная проверка

**Files:**
- Modify: `CommonUtils/AGENTS.md`
- Modify: `RevitUtils/AGENTS.md`
- Modify: `ExportModule/AGENTS.md`

- [ ] **Step 1: Обновить владельца класса в документации**

В `CommonUtils/AGENTS.md` добавить `SectionColorResolver` в таблицу File System.
В `RevitUtils/AGENTS.md` удалить строку resolver.
В `ExportModule/AGENTS.md` заменить ссылку `RevitUtils.Helpers.SectionColorResolver`
на `CommonUtils.FileSystem.SectionColorResolver`.

- [ ] **Step 2: Проверить форматирование затронутых проектов**

Run:

```powershell
dotnet format CommonUtils/CommonUtils.csproj --no-restore
dotnet format ExportModule/ExportModule.csproj --no-restore
```

Expected: обе команды завершаются с кодом 0.

- [ ] **Step 3: Собрать обязательные конфигурации**

Run:

```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

Expected: три сборки завершаются без ошибок.

- [ ] **Step 4: Проверить область изменений**

Run: GitNexus `detect_changes({scope: "compare", base_ref: "master"})`.

Expected: изменены только resolver, его единственный потребитель, проверки и документация; риск не выше LOW.

- [ ] **Step 5: Не создавать implementation-коммит автоматически**

Рабочее дерево уже содержит пользовательские изменения в
`SheetProcessorBase.cs` и других файлах. Оставить итоговый diff пользователю,
чтобы не включить чужие изменения в автоматический коммит.
