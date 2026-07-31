# R23 Verification Build Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сделать `Debug.R23` единственной обязательной конфигурацией обычной pre-commit/PR-проверки, не удаляя поддержку R19/R26.

**Architecture:** Меняются только репозиторные Markdown-инструкции. Slash-команда по умолчанию восстанавливает, форматирует и собирает `Debug.R23`; справочные команды и проектные конфигурации остальных Revit остаются доступными.

**Tech Stack:** Markdown; PowerShell; .NET CLI; MSBuild configuration `Debug.R23` (`net48`).

## Global Constraints

- Сохранить `Debug.R19`, `Release.R19`, `Debug.R26` и `Release.R26`.
- Не менять `.csproj`, `Directory.Build.props`, `Directory.Build.targets`, TFM, PolySharp и символы `REVIT20xx`.
- Обычная pre-commit/PR-проверка требует только `Debug.R23`.
- Ручные сборки R19/R26 остаются разрешёнными.
- Не затрагивать существующие пользовательские изменения в других файлах.

---

### Task 1: Синхронизировать правила обычной проверки

**Files:**
- Modify: `AGENTS.md:19`
- Modify: `CLAUDE.md:20`
- Modify: `CONTRIBUTING.md:62`
- Modify: `CONTRIBUTING.md:71`
- Modify: `.opencode/command/build-all-revit.md`

**Interfaces:**
- Consumes: существующая команда `/build-all-revit` и конфигурация `Debug.R23`.
- Produces: единое правило обычной проверки R23 во всех активных инструкциях.

- [ ] **Step 1: Обновить краткие репозиторные инструкции**

В `AGENTS.md` заменить описание команды на:

```markdown
| [`/build-all-revit`](.opencode/command/build-all-revit.md) | `dotnet format` + build `Debug.R23` |
```

В `CLAUDE.md` заменить только pre-commit-строку на:

```markdown
- Pre-commit: `Debug.R23`. R19/R26 собираются дополнительно только по явному запросу или перед релизом соответствующей версии.
```

Таблицу поддерживаемых TFM и три справочные команды `dotnet build` оставить без изменений.

- [ ] **Step 2: Обновить требования PR**

В `CONTRIBUTING.md` заменить правило 2 на:

```markdown
2. Build the verification config: `Debug.R23`. Build R19/R26 additionally when explicitly required for the target release.
```

В checklist заменить строку сборки на:

```markdown
- [ ] Verification build passes 0 errors: `Debug.R23`.
```

- [ ] **Step 3: Сделать slash-команду R23-only по умолчанию**

В `.opencode/command/build-all-revit.md` согласованно изменить:

- description и заголовок: форматирование плюс сборка R23;
- обязательный проверочный TFM: `Debug.R23` / Revit 2023 / `net48` / `REVIT2023`;
- default `tfms`: `R23`;
- pre-flight: проверять только токен `Debug.R23`, сохранив проверки SDK, solution и PolySharp;
- build procedure: restore с `--property:Configuration=Debug.R23`, затем build `--configuration Debug.R23 --no-restore`;
- summary: оставить строку `R23 (net48)` и убрать обязательные строки R19/R26;
- cross-references: описать R19/R26 как поддерживаемые дополнительные сборки, а не блокирующее требование обычной проверки.

Сохранить возможность явного `BUILD_TFMS=R19,R23,R26` для ручной расширенной проверки, но значение по умолчанию задать так:

```powershell
$tfms = if ($env:BUILD_TFMS) { $env:BUILD_TFMS -split ',' } else { 'R23' }
```

### Task 2: Проверить отсутствие противоречий и выполнить R23 build

**Files:**
- Verify: `AGENTS.md`
- Verify: `CLAUDE.md`
- Verify: `CONTRIBUTING.md`
- Verify: `.opencode/command/build-all-revit.md`

**Interfaces:**
- Consumes: обновлённые Markdown-правила.
- Produces: подтверждённую обычную проверку `Debug.R23` без изменений платформенных конфигураций.

- [ ] **Step 1: Проверить формулировки**

Run:

```powershell
rg -n "Pre-commit|Build the verification config|Verification build|build-all-revit|R19|R23|R26" AGENTS.md CLAUDE.md CONTRIBUTING.md .opencode/command/build-all-revit.md
```

Expected: обычная проверка везде указывает `Debug.R23`; упоминания R19/R26 относятся только к поддержке, справочным или явно дополнительным сборкам.

- [ ] **Step 2: Убедиться, что платформенные файлы не изменены этой задачей**

Run:

```powershell
git diff --name-only -- AGENTS.md CLAUDE.md CONTRIBUTING.md .opencode/command/build-all-revit.md Directory.Build.props Directory.Build.targets Directory.Packages.props
```

Expected: только четыре Markdown-файла с правилами; `Directory.Build.*` и `Directory.Packages.props` отсутствуют.

- [ ] **Step 3: Выполнить свежую проверочную сборку R23**

Run:

```powershell
dotnet restore RevitBIMFusion.sln --property:Configuration=Debug.R23
dotnet build RevitBIMFusion.sln --configuration Debug.R23 --no-restore --verbosity minimal
```

Expected: restore exit code 0; build exit code 0, 0 errors.

- [ ] **Step 4: Проверить diff**

Run:

```powershell
git diff --check
git status --short
```

Expected: нет whitespace errors; существующие изменения пользователя сохранены, новые изменения ограничены четырьмя файлами правил.

Коммит реализации не выполнять без отдельного запроса пользователя.
