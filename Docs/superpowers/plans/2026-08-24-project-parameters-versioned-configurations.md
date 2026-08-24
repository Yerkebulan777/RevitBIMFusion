# Поддержка только версионных конфигураций ProjectParametersExportModule Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Оставить у ProjectParametersExportModule только конфигурации Revit с суффиксом версии.

**Architecture:** Решение продолжает регистрировать существующий модуль в `Modules`. Его блок `ProjectConfigurationPlatforms` содержит записи лишь для `Debug/Release.R19…R26`; отсутствие обычных `Debug`/`Release` является намеренным и документируется в спецификации.

**Tech Stack:** Visual Studio solution format, MSBuild.

## Global Constraints

- Модуль поддерживает только `Debug/Release.R19…R26`.
- Все поддерживаемые конфигурации и платформы решения отображают модуль на `…|Any CPU`.
- Не изменять исходный код, `Directory.Build.props` и ссылки проектов.

---

### Task 1: Удаление обычных конфигураций модуля

**Files:**
- Modify: `RevitBIMFusion.sln:832-835,876-883`
- Modify: `Docs/superpowers/specs/2026-08-24-project-parameters-export-module-solution-design.md:9-15`

**Interfaces:**
- Consumes: GUID модуля `{D5E7A9F1-2C43-4B8D-9E61-7F0A3C5D8B2E}` в `RevitBIMFusion.sln`.
- Produces: 60 записей конфигураций для `Debug/Release.R19…R26` и документированное отсутствие обычных `Debug`/`Release`.

- [ ] **Step 1: Удалить обычные сопоставления модуля**

Удалить все 12 строк GUID `{D5E7A9F1-2C43-4B8D-9E61-7F0A3C5D8B2E}` с конфигурациями `Debug` и `Release`: по `ActiveCfg` и `Build.0` для `Any CPU`, `x64` и `x86`. Не изменять строки `Debug/Release.R19…R26`.

- [ ] **Step 2: Сверить документацию с решением**

Убедиться, что спецификация явно говорит: обычные `Debug` и `Release` не поддерживаются, а все поддерживаемые конфигурации отображаются на `Any CPU`.

- [ ] **Step 3: Проверить состав решения и записи конфигураций**

Run: `$guid = '{D5E7A9F1-2C43-4B8D-9E61-7F0A3C5D8B2E}'; $rows = Select-String -Path RevitBIMFusion.sln -Pattern ([regex]::Escape($guid)) | Select-Object -ExpandProperty Line; "Rows=$($rows.Count)"; "Plain=$(@($rows | Where-Object { $_ -match '\.(Debug|Release)\\|(Any CPU|x64|x86)\\.' }).Count)"; dotnet sln RevitBIMFusion.sln list`

Expected: `Rows=62` (60 конфигурационных строк и 2 строки проекта), `Plain=0`, а список содержит `ProjectParametersExportModule/ProjectParametersExportModule.csproj`.

- [ ] **Step 4: Проверить TFM поддерживаемых версий**

Run: `dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R19 -getProperty:TargetFramework -nologo; dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R23 -getProperty:TargetFramework -nologo; dotnet msbuild ProjectParametersExportModule/ProjectParametersExportModule.csproj -p:Configuration=Debug.R26 -getProperty:TargetFramework -nologo`

Expected: последовательно `net47`, `net48`, `net8.0-windows7.0`.

- [ ] **Step 5: Проверить diff и закоммитить**

Run: `git diff --check; git status --short`

Expected: изменены только `RevitBIMFusion.sln`, спецификация и этот план.

Run: `git add RevitBIMFusion.sln Docs/superpowers/specs/2026-08-24-project-parameters-export-module-solution-design.md Docs/superpowers/plans/2026-08-24-project-parameters-versioned-configurations.md; git commit -m "fix: оставить версионные конфигурации модуля"`

Expected: коммит удаляет только неподдерживаемые сопоставления и содержит актуальную документацию.
