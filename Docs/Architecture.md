# Архитектура решения

## Структура решения

```
RevitBIMFusion.sln
├── RevitBIMFusion/                 Host: точка входа, AppServices, лента UI
├── CommonUtils/                    Инфраструктура: логирование, файловая система
├── GeometryUtils/                  Инфраструктура: 2D-геометрия на нативном XYZ (Revit API)
├── RevitUtils/                     Инфраструктура: стабилизационные хелперы Revit API
├── DrawingExportModule/            Модуль: экспорт (PDF, DWG, NWC, IFC, DATA)
├── WorkerBridge/                   Модуль: интеграция с оркестратором (TaskFile / ResultFile XML)
├── AutoDimensionModule/            Модуль: авторазмеры на планах этажей
├── ProjectParametersExportModule/  Модуль: экспорт общих параметров в ФОП
└── VerticalReinforcementModule/    Модуль: армирование стен (каркас)

Installer/                          Per-user MSI (WiX 4); не в .sln — Release хоста собирает MSI
```

| Категория | Проект | Назначение |
|---|---|---|
| **Host** | `RevitBIMFusion` | `IExternalApplication`, лента, Composition Root |
| **Modules** | `DrawingExportModule`, `WorkerBridge`, `AutoDimensionModule`, `ProjectParametersExportModule`, `VerticalReinforcementModule` | Прикладная функциональность плагина |
| **Infra** | `CommonUtils`, `GeometryUtils`, `RevitUtils` | Стабилизационные и вспомогательные библиотеки без бизнес-логики |
| **Setup** | `Installer` | Подписанный MSI на год Revit: `%APPDATA%\Autodesk\Revit\Addins\<year>\` |

---

## Инициализация и композиция (`Composition Root`)

Все зависимости регистрируются явно в методе `AppServices.Initialize()` без использования DI-контейнеров:
- Обработчики команд (`Handler`) создаются на каждый вызов команды.
- Координаторы и процессоры используются повторно (reused).
- Команды выполняются внутри `ToolkitResolveScope` для корректного разрешения сборок зависимостей (включая Revit 2023+).

```
Application.OnStartup()
  ├── AssemblyResolver.Install()        # Резолвер зависимостей до инициализации логов
  ├── AbortOnIncompleteDeploy()         # Fail-fast при отсутствии критичных DLL
  ├── AppServices.Initialize()          # Регистрация сервисов и обработчиков
  ├── RibbonPanelBuilder.Create()       # Создание кнопок ленты
  └── REVITBIMFUSION_TASK_FILE?         # Headless-запуск через ExternalEvent
```

---

## Паттерн команд

Все команды приложения строятся по единому строгому шаблону:

```csharp
public sealed class ExportPdfCommand : RevitApplicationCommand<ExportPdfHandler>;
```

Обработчик реализует интерфейс `IApplicationCommandHandler.Execute(ExternalCommandData, out string message)` и сам управляет открытием и активацией документов. Асинхронные методы (`async/await`) внутри команд Revit API не используются.

---

## Модули системы

- **`DrawingExportModule`:** экспорт видов и листов в форматы PDF, DWG, NWC, IFC, DATA. Доступен интерактивно через ленту (выпадающее меню «EXPORT») и в фоновом режиме через WorkerBridge. Алгоритмы и пути: [`Docs/Export.md`](Export.md).
- **`WorkerBridge`:** адаптер фонового выполнения задач по XML-контракту (`TaskFile` / `ResultFile`). Контракт: [`Docs/BimPluginContract.md`](BimPluginContract.md).
- **`AutoDimensionModule`:** автоматическая расстановка цепочек размеров наружного периметра и внутренних помещений на планах этажей. Алгоритмы: [`Docs/AutoDimension.md`](AutoDimension.md).
- **`ProjectParametersExportModule`:** выгрузка параметров активного проекта в стандартный текстовый файл ФОП Revit.
- **`VerticalReinforcementModule`:** построение армирования несущих стен (в стадии разработки).

---

## Добавление нового модуля

1. Создать проект библиотеки классов и добавить ссылку на него в `RevitBIMFusion.csproj`.
2. Зарегистрировать сервисы и обработчик в `AppServices.Initialize()` и `ResolveHandlerType`.
3. Добавить кнопку на ленту в `RibbonPanelBuilder` (если команда интерактивная) или команду Worker в `WorkerCommandHandler` (если headless).

---

## Версионирование релизов

Версии решения централизованно задаются по схеме SemVer 2.0.0 в файле [`Directory.Version.props`](../Directory.Version.props) (импортируется из `Directory.Build.props`):
- `VersionPrefix`: основной номер версии (`X.Y.Z`).
- `VersionSuffix`: суффикс пре-релиза (`beta`, `rc`) или пустая строка для стабильного релиза.
- `AssemblyVersion` и `FileVersion`: четырёхзначные версии сборки (`X.Y.Z.0`).

История изменений каждого релиза ведётся в корневом файле [`CHANGELOG.md`](../CHANGELOG.md) в соответствии со стандартом Keep a Changelog. Процедура выпуска релиза описана в [`CONTRIBUTING.md → Release Versioning & Process`](../CONTRIBUTING.md#release-versioning--process).

---

## MSI-инсталлятор

Дистрибутив — per-user MSI на WiX 4 (`Installer/`). `Release.Rxx` собирает пакет **только этого** года Revit в `Output/ru-RU/`. F5, установка и удаление — `%APPDATA%\Autodesk\Revit\Addins\<year>\`. Сборка, подпись, инварианты upgrade/uninstall — [`Installer/AGENTS.md`](../Installer/AGENTS.md).

```powershell
dotnet build RevitBIMFusion.sln -c Release.R23   # Output/ru-RU/RevitBIMFusion-*-Revit2023.msi
```

F5, MSI и uninstall — `%APPDATA%\Autodesk\Revit\Addins\<year>\`. Установка снимает leftover `.addin` в `%ProgramData%`. `dotnet clean` хоста удаляет ту же APPDATA-копию.
