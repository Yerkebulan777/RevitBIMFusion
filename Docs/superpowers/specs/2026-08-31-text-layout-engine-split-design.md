# Design: упрощение раскладки текста (split + rename)

Дата: 2026-08-31  
Модуль: `AutoDimensionModule`  
Цель: сделать алгоритм раскладки размерного текста читаемым за счёт разбиения на стадии и понятных имён. Поведение не менять.

## Контекст

Сейчас вся логика Exact-движка в одном файле `Services/DimensionTextLayoutExactEngine.cs` (~586 строк). Документ `Docs/AutoDimension-TextLayout.md` описывает шаги 0 → 1 → 1b → 2, а код использует непрозрачные имена (`FixFitAll`, `PrepareSegments`, `Exact`).

Выбрано: **отдельные типы стадий + тонкий оркестратор**, плюс переименование всего surface (Session, тесты, docs).

## Архитектура

Папка `AutoDimensionModule/Services/TextLayout/`:

| Файл | Роль |
|------|------|
| `TextLayoutEngine.cs` | Оркестратор: `Run(input)` → Classify → FitOnLine → PlaceTerminals → PlaceLadder |
| `TextLayoutModels.cs` | DTO: `TextLayoutLine`, `TextLayoutSegment`, `TextLayoutDecision`, `TextLayoutInput`, `TextLayoutFrame` |
| `TextLayoutContext.cs` | Общее mutable-состояние одного прогона |
| `TextLayoutClassify.cs` | Шаг 0: FIT/SHORT, группы SHORT, координата `u`, модуль `m` |
| `TextLayoutFit.cs` | Шаг 1: длинные в слоты на линии (`v = 0`) |
| `TextLayoutTerminals.cs` | Шаг 1b: концевые SHORT на линии |
| `TextLayoutLadder.cs` | Шаг 2: ряды → выноска |
| `TextLayoutCollisions.cs` | Свободно ли / занять Outline / выноски |

Удалить (после переноса): `Services/DimensionTextLayoutExactEngine.cs`.

## Переименования

| Было | Стало |
|------|-------|
| `DimensionTextLayoutExactEngine` | `TextLayoutEngine` |
| `Plan` | `Run` |
| `FixFit` / `FixFitAll` | `FitOnLine` (с опциональным порядком сегментов) |
| `PlaceTerminalInlines` | `PlaceTerminals` |
| `PlaceViaLadder` | `PlaceLadder` |
| `PrepareSegments` | `Classify` |
| `DimensionTextLayoutExactInput` | `TextLayoutInput` |
| `DimensionTextLayoutDecision` | `TextLayoutDecision` |
| `DimensionTextLayoutLine` | `TextLayoutLine` |
| `DimensionTextLayoutSegment` | `TextLayoutSegment` |
| `ExactFrame` | `TextLayoutFrame` |
| `SegmentPlan` | `SegmentPlan` (внутренний тип в `TextLayoutModels`, без префикса Exact) |

Внутренние хелперы — короткие глаголы без префикса класса (`TrySlot`, `TryRow`, `TryLeaderCell`, `IsFree`, `Track`, …).

## Поток данных

```
Session.Place
  → TextLayoutInput
  → TextLayoutEngine.Run
       TextLayoutContext
       Classify → Segments[]
       FitOnLine → Decisions[FIT] + collisions
       PlaceTerminals → Decisions[terminal SHORT]
       PlaceLadder → Decisions[остаток]
  → IReadOnlyList<TextLayoutDecision>
  → Session пишет TextPosition
```

### `TextLayoutContext` (один на прогон)

- Входные: линия, sizing, options, widths, frame.
- Рабочие: `Segments` (после Classify), `Decisions[]`, индекс коллизий Outline, выноски этой цепочки, уровни рядов / `maxOccupiedLevel`.

### Границы стадий

| Стадия | Читает | Пишет | Не трогает |
|--------|--------|-------|------------|
| Classify | Input | только `Segments` | Decisions, коллизии |
| FitOnLine | Segments (`IsFit`) | Decisions FIT + Outline | чужие SHORT |
| Terminals | Segments (terminal SHORT) | Decisions концевых | ряды/выноски |
| Ladder | Segments без Decision | Decisions остатка | уже поставленные |
| Collisions | — | helpers для Fit/Terminals/Ladder | правил стадий |

`FitOnLine(order)` — тот же шаг 1 с явным порядком сегментов (тесты независимости порядка).

## Инварианты и ошибки

- Поведение и пороги (ε, FitSlots, PerpLevels, Leader*, RowAlongRule, TerminalAllowPerp, FitObstaclePolicy) без изменений.
- Нет новых exception-path: неудача = `IsPlaced = false` → Session `ResetTextPosition` + WRN `no-space`.
- После `Run` у каждого сегмента есть Decision (placed или missed).

## Тесты

- Переименовать `DimensionTextLayoutExactEngineTests` → `TextLayoutEngineTests`.
- Обновить типы/вызовы; сценарии и геометрические ассерты без изменений.
- `FixFit(order)` → `FitOnLine(order)` после Classify на том же context/engine.
- Критерий: `dotnet test AutoDimensionModule.Tests` зелёный.

## Документы (тот же коммит реализации)

- `Docs/AutoDimension-TextLayout.md` — пути и имена классов.
- `Docs/AutoDimension.md`, `AutoDimensionModule/AGENTS.md` — ссылки на `TextLayoutEngine` и файлы стадий.
- Смысл алгоритма в доке не переписывать — только имена и структура кода.
- Тест-проект: обновить `<Compile Include>` путей, если файлы линкуются явно.

## Вне скоупа

- `TextLayoutOptions`, `AlongIntervalIndex`, `DimensionTextOutline*` — без рефактора.
- Логика Revit в `DimensionTextLayoutSession` — только подмена имён вызова движка.
- Изменение поведения, порогов, XML-конфига.

## Риски

- GitNexus impact: LOW (Session + тесты).
- Главный риск — дрейф поведения при переносе; митигация: существующие unit-тесты как oracle, без правок ассертов по геометрии.
- Не раздувать абстракции: стадии — `internal sealed` типы/статические методы над `TextLayoutContext`, без DI и интерфейсов «на вырост».

## Критерии готовности

1. Код стадий в `Services/TextLayout/`, старый monolith удалён.
2. Имена совпадают с таблицей переименований и со стадиями документа.
3. Session и docs обновлены.
4. `dotnet test AutoDimensionModule.Tests` проходит.
)
