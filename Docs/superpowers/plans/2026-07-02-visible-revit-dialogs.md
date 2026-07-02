# Visible Revit Dialogs Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Показать реальные диалоги Revit на пять секунд, записать все кнопки в журнал и затем безопасно нажать выбранную кнопку, если пользователь не ответил.

**Architecture:** `RevitDialogMonitor` подписывается на `DialogBoxShowing` только для метаданных и никогда не вызывает `OverrideResult`. Фоновый Win32-опрос находит показанное окно `#32770`, журналирует элементы и через пять секунд нажимает предпочтительную, стандартную или единственную кнопку.

**Tech Stack:** C#, Revit API, Win32 `user32.dll`, Microsoft.Extensions.Logging, assert-based console checks.

---

### Task 1: Проверка выбора кнопки

**Files:**
- Create: `RevitUtils.Checks/RevitUtils.Checks.csproj`
- Create: `RevitUtils.Checks/Program.cs`
- Create: `RevitUtils/Properties/AssemblyInfo.cs`

- [x] **Step 1: Write the failing check**

Проверить, что предпочтительный control ID имеет приоритет, затем стандартная кнопка, затем единственная кнопка; неоднозначный набор без известной кнопки возвращает `null`.

- [x] **Step 2: Run check to verify it fails**

Run: `dotnet run --project RevitUtils.Checks/RevitUtils.Checks.csproj -c Debug.R26`
Expected: FAIL, потому что `RevitDialogMonitor` и `DialogButtonInfo` ещё не существуют.

### Task 2: Реальный монитор окна

**Files:**
- Create: `RevitUtils/Failures/RevitDialogMonitor.cs`

- [x] **Step 1: Implement the minimal monitor**

Добавить:

```csharp
public sealed class RevitDialogMonitor : IDisposable
{
    public RevitDialogMonitor(UIApplication application, ILogger logger);
}
```

Монитор подписывается на `DialogBoxShowing`, копирует `DialogId`/сообщение и известный control ID (`1001` или `1002`), опрашивает окна текущего процесса каждые 250 мс, журналирует кнопки и отправляет `BM_CLICK` не раньше пяти секунд.

- [x] **Step 2: Run check to verify it passes**

Run: `dotnet run --project RevitUtils.Checks/RevitUtils.Checks.csproj -c Debug.R26`
Expected: PASS с сообщением `Revit dialog checks passed.`

### Task 3: Подключение Worker и очистка

**Files:**
- Modify: `RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs`
- Modify: `RevitUtils/Failures/RevitDialogHandler.cs`

- [x] **Step 1: Replace the old event handler**

Создать `RevitDialogMonitor` перед `OpenAndActivateDocument`; удалить `TaskExecutor.OnDialogShowing` и ручную подписку.

- [x] **Step 2: Remove incorrect legacy behavior**

Удалить UI-блокирующую паузу и `Dialog_Revit_DocWarnDialog => IDRETRY`; исправить `TaskDialog_Missing_Third_Party_Updater` с `1002` на `1001`.

### Task 4: Документация и проверка

**Files:**
- Modify: `RevitUtils/AGENTS.md`
- Modify: `RevitBIMFusion/AGENTS.md`

- [x] **Step 1: Document actual behavior**

Описать пятисекундное окно, полное журналирование кнопок и безопасный порядок выбора.

- [x] **Step 2: Verify all targets**

Run:

```powershell
dotnet format
dotnet build -c Debug.R19
dotnet build -c Debug.R23
dotnet build -c Debug.R26
```

Expected: все команды завершаются с кодом `0`.

- [x] **Step 3: Verify GitNexus scope**

Run: `detect_changes(scope: "compare", base_ref: "master")`
Expected: только монитор диалогов, Worker и соответствующая документация.
