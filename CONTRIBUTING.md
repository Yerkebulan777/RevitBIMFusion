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

## PR checklist

- Создавайте ветку от `master`. Локально собирайте `Debug.R23`; CI проверяет `Debug.R19`, `Debug.R23` и `Debug.R26` с `-warnaserror`. Перед PR запускайте `dotnet format --verify-no-changes`.
- Новому модулю добавьте `AGENTS.md`. Правки WorkerBridge сверяйте с [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) и XSD.
- Пользовательские изменения внесите в [`CHANGELOG.md`](CHANGELOG.md), раздел `[Unreleased]`. Обновите документацию модуля, архитектуры или контракта, если они изменились.
- Новый формат экспорта подключайте через `IExportProcessor`. `CommonUtils` не использует Revit API; Worker export запускается через `TaskExecutor`. Композиция — `AppServices`, без DI-контейнера.
- Сверяйте Revit API, логи, обработку ошибок и обёртки с [`STYLEGUIDE.md`](STYLEGUIDE.md).

## Проверки перед коммитом

Нужны Node.js 22.22.1 или новее, npm, .NET SDK 10 и targeting packs .NET Framework 4.7/4.8. После клонирования из корня репозитория:

```powershell
npm ci
```

`prepare` подключает Husky. Перед коммитом хук выполняет:

1. `npx lint-staged`: Prettier форматирует подготовленные файлы поддерживаемых типов; C# пропускается.
2. `npm run typecheck`: сборка решения в `Debug.R23` с `-warnaserror`, без запуска и деплоя Revit.

`npm test` запускает те же тесты локально; CI выполняет их на каждой конфигурации. Любая ошибка хука останавливает коммит.

### Регрессия AutoDIM (агент / headless)

Чистая логика — `dotnet test AutoDimensionModule.Tests`. Полный прогон на модели — только через headless AUTODIM: сначала deploy хоста `Debug.R23`, затем `scripts/run-autodim.ps1` ([контракт](Docs/BimPluginContract.md#autodim), навык [run-autodim](.agents/skills/run-autodim/SKILL.md)). Скрипт не собирает add-in и не меняет `Documents/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml`. Плагин и runner используют этот общий пользовательский файл вне каталога установки DLL. Перед первым запуском сохраните H/V через AUTODIM → Settings в контрольной модели. Протокол runner без Revit: `scripts/test-run-autodim.ps1`. Успех пакета — `IsComplete` на каждом виде (полный Apply, размеры, видимость, чтение текста), не только метрики `U`/`C` в `report.md`.

## CI Runner

По умолчанию `build.yml` идёт на облачном `windows-2022`. Чтобы гонять CI на своей машине:

1. Установить .NET SDK 10, .NET Framework 4.7 и 4.8 Developer Pack (targeting packs для R19/R23/R24), Git, PowerShell 7 (`pwsh`).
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

Перед коммитом проверьте, можно ли удалить код, упростить решение и избежать замедления больших моделей или новой зависимости.
