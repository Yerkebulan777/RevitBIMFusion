# Flood-primary отбор периметральных стен

> **Статус:** реализовано (PR #30, merge `dd5bd8d1`).

## Цель

Убрать двойной симптом на `master`: лишние внутренние стены в выделении и пропуски
настоящего фасада. Причина — итоговый отбор `Wall` по единственному `ExteriorCycle`
(max |Area|): при срыве наружного кольца побеждает внутренний цикл.

Отбор стен становится **flood-primary** с порогами экспозиции; topology остаётся для
debug-контура и узкого fallback недоэкспонированных фасадных стен.

## Ограничения

- Не заменять геометрический фундамент (сетка + planar graph) с нуля.
- `ExteriorCycle` по-прежнему строится и кормит `PerimeterContourBuilder`.
- Production dimension — только прямые `Wall` (без изменений).
- Не в скоупе: corner-chain recovery, регионы двор/улица/комната, асимметрия
  «обе стороны Outside» как hard-reject.
- Поддерживаются `net47`, `net48`, `net8.0-windows`.
- Новые автотесты не обязательны в этой итерации.

## Текущее поведение (проблема)

```text
flood IsSegmentOutside → floodCandidates (evidence)
topology ExteriorCycle → для Wall итоговый периметр = только цикл
не-Wall → floodCandidates
```

Один срыв цикла даёт оба симптома сразу.

## Целевое поведение

```text
сбор футпринтов
  → штамп StampHalfWidth ≥ CellSize
  → flood
  → MeasureOutsideLength → пороги IsExposedEnough → основные кандидаты
  → ExteriorCycle ∩ (outside > 0) → topologyConfirmed (добор)
  → perimeter = floodCandidates ∪ topologyConfirmed
```

Для `Wall` и сторон BBox колонн действует одно правило экспозиции.
Колонны: 4 стороны BoundingBox проверяются по отдельности (не суммируются);
тело штампуется `MarkFilledRect` с pad ≥ `CellSize` (герметичность сетки).
Отбор — по реальным сторонам BBox + `IsExposedEnough`, не по одной точечной пробе.

## Правила отбора

### Пороги

Новые константы в `PlanDimensionThresholds`:

| Константа | Значение | Смысл |
|-----------|----------|--------|
| `PerimeterMinFacadeLengthMm` | 500 | абсолютный минимум наружной длины |
| `PerimeterFacadeRatio` | 0.5 | доля оси для осей длиннее 500 мм |
| `PerimeterGridCellMm` | 300 | явный порог шага сетки (сейчас захардкожен 300) |

`IsExposedEnough(outside, extent)`:

- `extent ≤ 500 мм` → `outside ≥ extent` (нужна вся ось);
- иначе → `outside ≥ 500 мм` **и** `outside ≥ 0.5 × extent`.

`outside = max(plus, minus)` по суммарным длинам сторон элемента (для тесселированной
дуги стороны складываются по `ElementId`).

### Штамп

`GridFloodFill.StampHalfWidth`: `max(halfWidth, CellSize)` вместо `max(halfWidth, CellSize * 0.5)`.
Цель — снизить протечки 4-связного BFS на диагоналях и тонких стенах.

### Topology fallback

Стена добавляется в периметр, если одновременно:

1. её `SourceId` входит в `ExteriorCycle`;
2. у неё есть ненулевое flood-свидетельство (`max(plus, minus) > 0`);
3. она ещё не прошла пороги (иначе уже в основных кандидатах).

Нулевой flood topology самостоятельно не восстанавливает.

## Изменения по файлам

| Файл | Суть |
|------|------|
| `RevitUtils/Helpers/GridFloodFill.cs` | `StampHalfWidth ≥ CellSize`; `MeasureOutsideLength` (длина снаружи по сторонам); сохранить совместимость `VoteOutsideSide` / семплирования с отбором |
| `AutoDimensionModule/Core/PlanDimensionThresholds.cs` | пороги `PerimeterMinFacadeLengthMm`, `PerimeterFacadeRatio`, при необходимости `PerimeterGridCellMm` |
| `AutoDimensionModule/Services/PerimeterElementFinder.cs` | flood-primary + `IsExposedEnough`; `SelectPerimeterElements` без Wall=`ExteriorCycle`-only; topologyConfirmed |
| `AutoDimensionModule/AGENTS.md` | описание отбора |
| `Docs/AutoDimension.md` | шаг 1: flood-primary, пороги, fallback |

Сигнатура `FindPerimeterElements` может остаться; внутренний контракт
`CollectFloodCandidates` расширяется до evidence (candidates + anyOutside + reject stats).

## Логи

`Perimeter classification` (Debug/Information — по принятому стилю DIM-логов):

- `selected`
- `absoluteRejected` / `ratioRejected` (и при необходимости `columnRejected`)
- `topologyConfirmed=[id, …]`

Сводка collector сохраняет `floodWalls` / `exteriorWalls` / `segments` / размер сетки —
расхождение `floodWalls` и `exteriorWalls` остаётся диагностикой качества цикла, но больше
не означает «периметр = цикл».

## Критерий успеха

1. На плане с разрывами/внутренним двором: фасадные стены в выделении.
2. Внутренние перегородки не попадают массово только из‑за победы внутреннего цикла.
3. Debug-контур по-прежнему строится из `ExteriorCycle` (с существующими fallback).
4. Сборка `Debug.R19` / `Debug.R23` / `Debug.R26` без ошибок.

## Вне скоупа (следующим этапом)

- Corner-chain recovery между выбранными фасадами.
- Разметка регионов двор/улица/комната (направление из `Docs/AutoDimension.md`).
- Hard-reject при существенной экспозиции **обеих** сторон (осторожно при полной протечке).
