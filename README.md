# RevitBIMFusion

RevitBIMFusion — это комплексное решение для Autodesk Revit, предназначенное для автоматизации и расширения функциональности BIM-проектирования. Плагин поддерживает Revit версии 2019–2026 и построен на современной архитектуре с использованием Dependency Injection, модульной структуры и структурированного логирования.

## Особенности

- **Многоверсионная поддержка**: Работает с Revit 2019–2026
- **Современная архитектура**: DI через `Microsoft.Extensions.DependencyInjection`, хостинг через `Microsoft.Extensions.Hosting`
- **Структурное логирование**: Serilog с поддержкой `Microsoft.Extensions.Logging`
- **Модульная структура**: Расширяемая система модулей
- **3 отдельные кнопки экспорта**: PDF / DWG / NWC на риббоне
- **WorkerBridge**: Интеграция с внешним BIM Worker-оркестратором (Telegram Bot) через JSON-контракт
- **Кроссплатформенность**: Поддержка .NET Framework 4.7/4.8 и .NET 8.0-windows

## Архитектура

```
RevitBIMFusion.sln
├── RevitBIMFusion/      (Host)   — точка входа, DI-корень, риббон
├── CommonUtils/         (Infra)  — инфраструктура команд, хостинг
├── RevitUtils/          (Infra)  — хелперы Revit API (frozen zone)
├── ExportModule/        (Module) — экспорт PDF/DWG/NWC
└── WorkerBridge/        (Bridge) — мост к внешнему BIM Worker
```

> Подробная диаграмма архитектуры, потоки запуска и паттерн команд — в [`Docs/Architecture.md`](Docs/Architecture.md).

## Технологии

| Библиотека | Назначение |
|-----------|-----------|
| `Microsoft.Extensions.Hosting` | DI и хостинг |
| `Serilog` + `Serilog.Extensions.Logging` | Логирование |
| `Nice3point.Revit.Toolkit` | Интеграция с Revit API |
| `System.Text.Json` | JSON (WorkerBridge) |

## Быстрый старт

```powershell
dotnet build -c "Debug.R25"
```

> Все команды сборки, правила кодинга и CI/CD — в [`CONTRIBUTING.md`](CONTRIBUTING.md).

## Документация

| Файл | Содержимое |
|------|-----------|
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | Правила разработки, сборка, PR-процесс, coding standards |
| [`Docs/Architecture.md`](Docs/Architecture.md) | Архитектура решения, поток запуска, паттерн команд |
| [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) | Контракт TaskFile/ResultFile JSON для WorkerBridge |
| [`Docs/TaskFile.schema.json`](Docs/TaskFile.schema.json), [`Docs/ResultFile.schema.json`](Docs/ResultFile.schema.json) | JSON Schema для WorkerBridge-контракта |
| [`Docs/Performance.md`](Docs/Performance.md) | Паттерны производительности |
| [`Docs/Modules.md`](Docs/Modules.md) | Полный индекс модулей с таблицами файлов |
| [`Docs/Recommendations.md`](Docs/Recommendations.md) | Стратегические рекомендации, риски, best practices |
| [`Docs/USER_GUIDE.md`](Docs/USER_GUIDE.md) | Пользовательское руководство |

### AGENTS.md по модулям (для AI-агентов)

| Модуль | AGENTS.md |
|--------|-----------|
| RevitBIMFusion (хост) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) |

## Поддержка версий

| Revit | Target Framework | Конфигурация | Статус |
|-------|-----------------|-------------|--------|
| 2019  | .NET Framework 4.7 | R19 | ✅ Поддерживается |
| 2023  | .NET Framework 4.8 | R23 | ✅ Поддерживается |
| 2024  | .NET Framework 4.8 | R24 | ✅ Поддерживается |
| 2025  | .NET 8.0-windows | R25 | ✅ Поддерживается |
| 2026  | .NET 8.0-windows | R26 | ✅ Поддерживается |

## Лицензия

Проект распространяется под лицензией MIT. Подробности — в файле [`LICENSE.txt`](LICENSE.txt).
