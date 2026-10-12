# Contributing

## Stability Review

Перед релизом или крупным рефакторингом.

### Revit UI thread

- Нет `Thread.Sleep()` на UI-потоке Revit.
- Нет длинных циклов без прогресса/диагностики (5+ с без обратной связи).
- Нет бессмысленных `SpinWait.SpinOnce()`.

### Memory

- Нет `get_Geometry()` на каждом элементе без нужды.
- `FilteredElementCollector` — с `OfClass` / `OfCategory` / `WherePasses`.
- Нет повторной материализации той же коллекции.

### User data

- Нет `doc.Delete()` без бэкапа или явного подтверждения.
- Не коммитить TX до основной операции, если сбой экспорта оставит лишние правки.
- Не пропускать листы/элементы молча — в логе достаточно контекста.

### Errors

- Пустой `catch { }` запрещён.
- WorkerBridge пишет `ResultFile` на ожидаемых ошибках (иначе таймаут у оркестратора).
- `CannotExport` диагностируется из лога.

Сборка: [`AGENTS.md → Build`](AGENTS.md#build). Frozen zone: [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md).

```powershell
rg "Thread\.Sleep|SpinWait|Debug\.Fail|Debug\.WriteLine|catch\s*\{\s*\}" -g "*.cs"
rg "File\.Move|Context\.UiApplication|NET5_0_OR_GREATER|REVIT20" -g "*.cs"
```

Стиль кода: [`STYLEGUIDE.md`](STYLEGUIDE.md). Платформы: [`AGENTS.md → Build`](AGENTS.md#build).

## PR Rules

1. Ветка от `master`.
2. Локально `Debug.R23`; CI — `Debug.R19` / `Debug.R23` / `Debug.R26`.
3. Новый модуль — свой `AGENTS.md`.
4. Правки WorkerBridge — сверка с `Docs/BimPluginContract.md` и XSD.
5. Пользовательские изменения — [`CHANGELOG.md`](CHANGELOG.md) в `[Unreleased]`.

## Pre-commit

Для настройки хуков нужен Node.js 22.22.1 или новее, npm, .NET SDK 10 и targeting packs .NET Framework 4.7/4.8. После клонирования выполните в корне репозитория:

```powershell
npm ci
```

Скрипт `prepare` подключает Husky. Перед каждым коммитом хук выполняет:

1. `npx lint-staged`: Prettier форматирует подготовленные к коммиту файлы поддерживаемых типов; C# пропускается.
2. `npm run typecheck`: сборка решения в `Debug.R23` с `-warnaserror`, без запуска и деплоя Revit.
3. `npm test`: все тесты `AutoDimensionModule.Tests`.

Любая ошибка останавливает коммит. Те же команды можно запускать вручную.

## CI Runner

По умолчанию `build.yml` идёт на облачном `windows-2022`. Чтобы гонять CI на своей машине:

1. Установить .NET 8 SDK, .NET Framework 4.7 и 4.8 Developer Pack (targeting packs для R19/R23), Git, PowerShell 7 (`pwsh`).
2. Settings → Actions → Runners → **New self-hosted runner** (Windows x64) — выполнить показанные команды; `.\config.cmd` с `--runasservice`, чтобы раннер жил без входа в систему.
3. Settings → Secrets and variables → Actions → **Variables**: `CI_RUNNER` = `["self-hosted","windows"]`.

Вернуть облако — удалить `CI_RUNNER`. Матрица R19/R23/R26 на одном раннере идёт последовательно. Раннер исполняет код из PR — не включать его для публичного репозитория или PR из форков.

## Release Versioning & Process

SemVer 2.0.0 в [`Directory.Version.props`](Directory.Version.props) (`VersionPrefix` / `VersionSuffix` / `AssemblyVersion` / `FileVersion`).

1. Обновить `Directory.Version.props`.
2. Перенести `[Unreleased]` в `CHANGELOG.md` → `## [X.Y.Z] - YYYY-MM-DD`.
3. Сборка и тесты:
   ```powershell
   dotnet test AutoDimensionModule.Tests
   dotnet build RevitBIMFusion.sln -c "Debug.R19"
   dotnet build RevitBIMFusion.sln -c "Debug.R23"
   dotnet build RevitBIMFusion.sln -c "Debug.R26"
   ```
4. Подписанный MSI на каждый год ([`Installer/AGENTS.md`](Installer/AGENTS.md)):
   ```powershell
   foreach ($c in 'Release.R19','Release.R23','Release.R24','Release.R25','Release.R26') {
     dotnet build RevitBIMFusion.sln -c $c -p:SignThumbprint=<thumbprint>
   }
   ```
5. Коммит, тег, push:
   ```powershell
   git commit -am "chore(release): vX.Y.Z"
   git tag -a vX.Y.Z -m "Release vX.Y.Z"
   git push origin master --tags
   ```

## PR Review

- CI (`Debug.R19` / `Debug.R23` / `Debug.R26`, `-warnaserror`) и `dotnet format --verify-no-changes`.
- Новый формат экспорта — через `IExportProcessor`, не правкой логики `ExportCoordinator`.
- `CommonUtils` без Revit API. Worker export — через `TaskExecutor`.
- Композиция — `AppServices`, без DI-контейнера.
- Документы: `CHANGELOG` (user-facing), `AGENTS.md` модуля, контракт/архитектура при их смене.
- Revit API, логирование, ошибки, обёртки — [`STYLEGUIDE.md`](STYLEGUIDE.md).

Перед коммитом: можно ли удалить файл/класс/метод; проще ли; не замедлит ли большие модели; нужна ли зависимость.
