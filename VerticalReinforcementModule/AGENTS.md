# VerticalReinforcementModule — Руководство по AI-агенту

> Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Каркас модуля армирования стен. Точка входа в Ribbon: сбор геометрии стен (`OST_Walls`), расчёт раскладки стержней и шпилек, создание арматуры. На текущем этапе модуль находится в стадии каркаса (заготовка архитектуры).

## Структура

| Путь | Роль |
|------|------|
| `Commands/WallReinforcementCommand.cs` | Команда Revit: проверка вида/выборки, сбор `Wall` и запуск обработчика |
| `Core/WallReinforcementConstants.cs` | Константы раскладки, защитных слоёв и шагов стержней |
| `Models/WallReinforcementModels.cs` | Модели геометрии и планов армирования (`WallReinforcementPlan`, стержни, шпильки) |

## Точка входа

Кнопка в ленте вызывает `WallReinforcementCommand.Execute`. Проверяет выбранные стены или запрашивает интерактивный выбор `OST_Walls`.

## Кросс-версионность

Revit API 2023+ (`Debug.R19`, `Debug.R23`, `Debug.R26`). Использовать условную компиляцию при различиях в API арматуры между версиями.

## Константы-плейсхолдеры

`AnchorageLengthMm` (300) и `LapSpliceMm` (400) — предварительные значения, требующие уточнения по СП 63.13330. При рефакторинге сохранять соответствующие комментарии в `WallReinforcementConstants.cs`.

## Вне области (не реализовывать в каркасе)

Полная генерация элементов `Rebar`, диалог настроек, интеграция с Worker, модульные тесты и детальная документация реализуются на последующих этапах.

## Заготовки кода — не удалять

Модуль находится в стадии запланированного каркаса. Классы и DTO без внешних вызовов являются заготовками под реализацию этапов армирования и не подлежат удалению:
- `Models/WallReinforcementModels.cs` — DTO `WallGeometryInput`, `VerticalBarPlan`, `HorizontalBarPlan`, `StudPlan`, `StudShape`, `WallReinforcementPlan`
- `Core/WallReinforcementConstants.cs` — константы раскладки и вспомогательные функции
- `WallReinforcementResult.Cancelled()` и ветка `IsCancelled` в обработчике команды
