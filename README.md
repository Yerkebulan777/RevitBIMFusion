# RevitBIMFusion

RevitBIMFusion — это комплексное решение для Autodesk Revit, предназначенное для автоматизации и расширения функциональности BIM-проектирования. Плагин поддерживает Revit версии 2023-2026 и построен на современной архитектуре с использованием MVVM, Dependency Injection и структурированного логирования.

## Особенности

- **Многоверсионная поддержка**: Работает с Revit 2023, 2024, 2025 и 2026
- **Современная архитектура**: MVVM с CommunityToolkit.Mvvm, DI через Microsoft.Extensions.Hosting
- **Структурированное логирование**: Serilog с поддержкой Microsoft.Extensions.Logging
- **Модульная структура**: Расширяемая система модулей для различных задач
- **Кроссплатформенность**: Поддержка .NET Framework 4.8 и .NET 8.0

## Архитектура проекта

### Core
- **RevitBIMFusion**: Основной плагин-хост с контейнером DI и ribbon UI

### Modules
Модули бизнес-логики, реализующие специфичную функциональность:
- **Apartography**: Анализ помещений, группировка и определение границ квартир
- **SiteLayout**: Планировка участка и обработка границ
- **LintelMaster**: Группировка и управление перемычками
- **LevelAssignment**: Логика назначения уровней этажей
- **ExportModule**: Процессоры экспорта данных
- **ResaveGuard**: Защита документа от повторного сохранения
- **ExampleModule**: Пример/шаблон модуля для справки

### Infrastructure
Общие библиотеки инфраструктуры и утилиты:
- **AIManager**: Интеграция с OpenAI и AI-сервисы
- **RevitUtils**: Помощники и расширения Revit API
- **CommonUtils**: Общие утилиты, DI, модульность, файловая система, защиты

### UI
Проекты пользовательского интерфейса и WPF библиотеки:
- **AIAssistant**: UI окно AI-ассистента и модели представления
- **PdfTableExtractor**: UI извлечения таблиц из PDF
- **Wpf.Ui**: Современная библиотека WPF UI
- **Wpf.Ui.Abstractions**: Абстракции и интерфейсы WPF UI

## Технологии

### Основные библиотеки
- **Microsoft.Extensions.Hosting** — DI и хостинг
- **Serilog** + **Serilog.Extensions.Logging** — Логирование
- **Nice3point.Revit.Toolkit** — Интеграция с Revit API

### Дополнительные пакеты
- **Newtonsoft.Json** — Работа с JSON
- **ClosedXML** — Работа с Excel
- **Tabula** — Извлечение данных из PDF
- **Dapper** — Доступ к данным
- **TextCopy** — Работа с буфером обмена

## ⚠️ КРИТИЧЕСКОЕ ТРЕБОВАНИЕ: Универсальный код

**ВЕСЬ код ДОЛЖЕН быть совместим с ОБЕИМИ платформами: .NET Framework 4.8 И .NET 8.0-windows**

### Правила написания кода:
1. ✅ Пишите код, который компилируется на обеих платформах без условной компиляции (когда это возможно)
2. ✅ Используйте `#if NET5_0_OR_GREATER` или `#if !NET5_0_OR_GREATER` ТОЛЬКО когда API платформ различаются
3. ✅ Тестируйте сборку на обеих конфигурациях: `Debug.R23` (net48) и `Debug.R25` (net8.0-windows)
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
- .NET Framework 4.8 (для Revit 2023-2024)
- .NET 8.0 SDK (для Revit 2025-2026)
- Установленный Revit 2023-2026

### Конфигурации сборки
- Debug R23, Debug R24, Debug R25, Debug R26
- Release R23, Release R24, Release R25, Release R26

### Настройка путей к Revit
Путь к Revit задается в файле проекта RevitBIMFusion.csproj:
```xml
<StartProgram>C:\Program Files\Autodesk\Revit $(RevitVersion)\Revit.exe</StartProgram>
```

## Nullable Reference Types Configuration

Проект использует унифицированный подход к настройке nullable reference types:
- Nullable reference types включены глобально через `Directory.Build.props`
- Отдельные файлы проекта и исходного кода не содержат избыточных nullable директив
- Это обеспечивает согласованность во всех модулях решения

## Лицензия

Этот проект распространяется под лицензией MIT. Подробности см. в файле LICENSE.txt.

## Поддержка версий

| Revit | .NET Framework | Статус |
|-------|----------------|--------|
| 2023  | .NET Framework 4.8 | Поддерживается |
| 2024  | .NET Framework 4.8 | Поддерживается |
| 2025  | .NET 8.0 | Поддерживается |
| 2026  | .NET 8.0 | Поддерживается |