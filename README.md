# RevitBIMFusion

RevitBIMFusion — это комплексное решение для Autodesk Revit, предназначенное для автоматизации и расширения функциональности BIM-проектирования. Плагин поддерживает Revit версии 2019-2026 и построен на современной архитектуре с использованием Dependency Injection, модульной структуры и структурированного логирования.

## Особенности

- **Многоверсионная поддержка**: Работает с Revit 2019, 2023, 2024, 2025 и 2026
- **Современная архитектура**: DI через Microsoft.Extensions.DependencyInjection, хостинг через Microsoft.Extensions.Hosting
- **Структурное логирование**: Serilog с поддержкой Microsoft.Extensions.Logging
- **Модульная структура**: Расширяемая система модулей для различных задач
- **Кроссплатформенность**: Поддержка .NET Framework 4.8 и .NET 8.0-windows

## Архитектура проекта

> Полная диаграмма с обоснованием категорий — в [`Docs/Architecture.md`](Docs/Architecture.md#категории-проектов). Краткая сводка:

| Категория | Проект | Что делает |
|---|---|---|
| **Host** | `RevitBIMFusion` | Точка входа AddIn, DI-корень, риббон, dispatched commands |
| **Module** (feature) | `ExportModule` | Экспорт в PDF/DWG/NWC — пользовательская фича |
| **Bridge** (adapter) | `WorkerBridge` | Мост к внешнему BIM-Worker-оркестратору (Telegram Bot и др.) через контракт `TaskFile`/`ResultFile` JSON. **Это не feature module** — адаптер к внешней системе. |
| **Infrastructure** | `CommonUtils`, `RevitUtils` | Stateless хелперы, используются другими проектами |

### Core
- **RevitBIMFusion**: Основной плагин, объединяющий все модули и предоставляющий пользовательский интерфейс

### Modules
- **ExportModule**: Модуль экспорта в различные форматы (PDF, DWG, NWC)

### Bridges
- **WorkerBridge**: Мост к внешнему BIM-Worker-оркестратору (контракт `TaskFile`/`ResultFile` JSON, см. [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md)). Может дёргаться как из Telegram-бота, так и из любого другого фронт-енда.

### Utils
- **CommonUtils**: Общие утилиты, инфраструктура команд (`ICommandHandler`, `DispatchedRevitCommand<THandler>`, `CommandContext`), хостинг (`ServiceProviderHost`)
- **RevitUtils**: Специфичные для Revit утилиты и расширения (CategoryHelper, GeometryHelper, ParameterHelper, и др.)

## Технологии

### Основные библиотеки
- **Microsoft.Extensions.Hosting** — DI и хостинг
- **Serilog** + **Serilog.Extensions.Logging** — Логирование
- **Nice3point.Revit.Toolkit** — Интеграция с Revit API

### Дополнительные пакеты
- **System.Text.Json** — Работа с JSON (используется в `WorkerBridge`)
- **Microsoft.Win32** (через `UseWPF=true`) — WPF-файловые диалоги

## ⚠️ КРИТИЧЕСКОЕ ТРЕБОВАНИЕ: Универсальный код

**ВЕСЬ код ДОЛЖЕН быть совместим с ОБЕИМИ платформами: .NET Framework 4.8 И .NET 8.0-windows**

### Правила написания кода:
1. ✅ Пишите код, который компилируется на всех трёх платформах без условной компиляции (когда это возможно)
2. ✅ Используйте `#if NET5_0_OR_GREATER` или `#if !NET5_0_OR_GREATER` ТОЛЬКО когда API платформ различаются
3. ✅ **Обязательно тестируйте сборку на всех 3 ключевых конфигурациях:** `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows)
4. ❌ НИКОГДА не используйте API эксклюзивные для .NET 8.0 без защиты условной компиляцией
5. ❌ НИКОГДА не предполагайте, что код будет работать только на одной версии платформы

**Пример универсального кода:**
```csharp
// Универсальная инициализация с условной компиляцией
private static readonly Version _osVersion =
#if NET5_0_OR_GREATER
    Environment.OSVersion.Version;  // Для .NET 5+
#else
    GetOSVersionFromRegistry();     // Fallback для .NET Framework 4.8
#endif

#if !NET5_0_OR_GREATER
// Метод только для .NET Framework 4.8
private static Version GetOSVersionFromRegistry()
{
    // Реализация через реестр
}
#endif
```

---

## Сборка

Для сборки проекта требуется:
- Visual Studio 2022
- .NET Framework 4.7 (для Revit 2019)
- .NET Framework 4.8 (для Revit 2023-2024)
- .NET 8.0 SDK (для Revit 2025-2026)
- Установленный Revit 2019, 2023-2026

### Конфигурации сборки
- Debug R19, Debug R23, Debug R24, Debug R25, Debug R26
- Release R19, Release R23, Release R24, Release R25, Release R26

### Настройка путей к Revit
Путь к Revit задается в файле проекта RevitBIMFusion.csproj:
```xml
<StartProgram>C:\Program Files\Autodesk\Revit $(RevitVersion)\Revit.exe</StartProgram>
```

## Документация

| Файл | Содержимое |
|------|-----------|
| [`Docs/Architecture.md`](Docs/Architecture.md) | Архитектура решения, поток запуска, паттерн команд, модульная система |
| [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) | Контракт TaskFile/ResultFile JSON для WorkerBridge |
| [`Docs/Performance.md`](Docs/Performance.md) | Паттерны производительности при работе с элементами Revit |
| [`Docs/Modules.md`](Docs/Modules.md) | Полный индекс модулей с таблицами файлов |

### AGENTS.md по модулям

| Модуль | AGENTS.md |
|--------|-----------|
| RevitBIMFusion (хост) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) |

## Nullable Reference Types Configuration

Проект использует унифицированный подход к настройке nullable reference types:
- Nullable reference types включены глобально через `Directory.Build.props`
- Отдельные файлы проекта и исходного кода не содержат избыточных nullable директив
- Это обеспечивает согласованность во всех модулях решения

## Лицензия

Этот проект распространяется под лицензией MIT. Подробности см. в файле LICENSE.txt.

## Поддержка версий

| Revit | Target Framework | Конфигурация | Статус |
|-------|-----------------|-------------|--------|
| 2019  | .NET Framework 4.7 | R19 | Поддерживается |
| 2023  | .NET Framework 4.8 | R23 | Поддерживается |
| 2024  | .NET Framework 4.8 | R24 | Поддерживается |
| 2025  | .NET 8.0-windows | R25 | Поддерживается |
| 2026  | .NET 8.0-windows | R26 | Поддерживается |