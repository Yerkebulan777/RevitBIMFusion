# Выравнивание ProjectParametersExportModule Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Добавить модуль экспорта параметров в решение с теми же конфигурациями Revit, что и остальные модули.

**Architecture:** `Directory.Build.props` остаётся единственной точкой выбора TFM по конфигурации. В файл решения добавляется только регистрация существующего проекта и его сопоставления `Debug/Release.R19…R26`, чтобы Visual Studio передавала модулю ту же конфигурацию, что хосту.

**Tech Stack:** Visual Studio solution format, MSBuild, .NET SDK.

## Global Constraints

- Модуль должен собираться для `net47`, `net48` и `net8.0-windows7.0` вместе с RevitBIMFusion.
- Не изменять исходный код, `Directory.Build.props` и ссылки между проектами.
- Сохранить экспорт ФОП доступным в Revit 2019–2026.

---

### Task 1: Регистрация модуля в решении

**Files:**
- Modify: `RevitBIMFusion.sln`

**Interfaces:**
- Consumes: `ProjectParametersExportModule/ProjectParametersExportModule.csproj` и выбор TFM из `Directory.Build.props`.
- Produces: Конфигурация решения, передающая модулю `Debug/Release.R19…R26` синхронно с RevitBIMFusion.

- [ ] **Step 1: Зафиксировать исходное несоответствие конфигураций**

Run: `dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R19 -getProperty:Configuration,TargetFramework -nologo`

Expected: `Configuration` равно `Debug.R19`, а `TargetFramework` равно `net47`; отсутствие модуля в `.sln` означает, что Visual Studio не имеет такого сопоставления для него.

- [ ] **Step 2: Добавить проект и сопоставления конфигураций**

В `RevitBIMFusion.sln` добавить проект `ProjectParametersExportModule\\ProjectParametersExportModule.csproj` в папку `Modules`. Для его GUID добавить пары `ActiveCfg` и `Build.0` для `Debug.R19`, `Debug.R23`, `Debug.R24`, `Debug.R25`, `Debug.R26`, `Release.R19`, `Release.R23`, `Release.R24`, `Release.R25`, `Release.R26`, `Debug` и `Release`; каждая пара использует одноимённую конфигурацию `Any CPU`, как у `VerticalReinforcementModule`.

- [ ] **Step 3: Проверить синтаксис и ожидаемый состав решения**

Run: `dotnet sln RevitBIMFusion.sln list`

Expected: список содержит `ProjectParametersExportModule/ProjectParametersExportModule.csproj`.

- [ ] **Step 4: Проверить TFM трёх целевых конфигураций**

Run: `dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R19 -getProperty:TargetFramework -nologo; dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R23 -getProperty:TargetFramework -nologo; dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R26 -getProperty:TargetFramework -nologo`

Expected: последовательно `net47`, `net48`, `net8.0-windows7.0`.

- [ ] **Step 5: Собрать современную конфигурацию**

Run: `dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R26 --no-restore`

Expected: сборка завершается без ошибки несовместимости TFM.

- [ ] **Step 6: Проверить область изменений и закоммитить**

Run: `git diff --check; git status --short`

Expected: изменён только `RevitBIMFusion.sln`, помимо уже закоммиченной спецификации и плана.

Run: `git add RevitBIMFusion.sln docs/superpowers/plans/2026-08-24-project-parameters-export-module-solution.md; git commit -m "fix: добавить модуль экспорта параметров в решение"`

Expected: коммит содержит только регистрацию модуля, её конфигурации и план.

