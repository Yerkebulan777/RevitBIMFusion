# `BoundaryWeight.RoomHole` — вес внутренних дыр помещения

## Цель

Дать отдельный вес граням **внутренних дыр** комнаты (колонны/шахты в полигоне
помещения), если ограничивающий элемент **реально видим** на активном виде. Распознавание —
только по геометрии петель IFC finish-контура (не max-площадь = дыра), не по «Группе модели».
Геометрия дыры **всегда** перекрывает опознанную группу (`Wall`, `Finish`, …).

Одновременно схлопнуть `Column` в `Auxiliary` (один порог длины 1500 мм), чтобы шкала снова
была `0…5` и `Invisible` остался `5`.

## Область

Изменяются:

- `AutoDimensionModule/Models/DimensionModels.cs` — enum `BoundaryWeight`;
- `AutoDimensionModule/Core/DimensionThresholds.cs` — `MinLengthMmForWeight`;
- `AutoDimensionModule/Services/BoundaryWeightResolver.cs` — «Колонны монолитные» → `Auxiliary`;
- `AutoDimensionModule/Services/RoomBoundaryCollector.cs` — двухфазный `ProcessRoom`;
- документация: `Docs/AutoDimension-Rooms.md` (§6.4а, таблица весов, пороги, глоссарий),
  `AutoDimensionModule/AGENTS.md`.

Не изменяются:

- геометрический отсев `RoomHole` (позже; сейчас только временный порог длины 5 мм);
- merge / offset / `RoomBoundaryFilter` / extender / периметр — кроме косвенного эффекта
  нового веса и слияния `Column`→`Auxiliary` на пороге отсева;
- критерий дыры: тот же, что у `GeometryHelper.RegisterRoomPolygon` (внешний = max \|signed area\|).

## Шкала весов

| # | `BoundaryWeight` | Порог длины, мм | Правило |
|---|------------------|-----------------|---------|
| 0 | `RoomHole` | 5 | видимая грань внутренней дыры (геометрия петли) |
| 1 | `Insulation` | 25 | «Утеплители» |
| 2 | `Wall` | 50 | «Стены наружные» / «Стены внутренние» / «Перегородки» |
| 3 | `Finish` | 150 | «Отделка» / «Фасады» |
| 4 | `Auxiliary` | 1500 | «Витражи» / «Временные конструкции» / «Колонны монолитные» |
| 5 | `Invisible` | 5000 | невидимо на виде / нет элемента / нет опознанной группы |

Enum `Column` удаляется. Имя объединённой категории — `Auxiliary` (уже в коде; «не основные»
границы для размерной логики).

Порог 5 мм у `RoomHole` — временный placeholder до геометрического отсева (вне скоупа этого
изменения).

## Пайплайн сбора (шаг 6)

```text
ProcessRoom(room):
  pass 1 — для каждой IFC CurveLoop:
    resolve ElementId (как сейчас, lastResolved на петлю)
    tessellate → points + elementId на кривую
    накопить polygon; посчитать |area|
  outerIndex = argmax |area|

  pass 2 — для каждой петли / кривой / сегмента:
    if loopIndex != outerIndex:          # дыра
      element видим на view → RoomHole
      иначе (нет элемента / невидим) → Invisible
      // «Группу модели» не читаем
    else:                                # внешний контур
      BoundaryWeightResolver.Resolve(element, view)  # кэш по ElementId
    AddSegments(...)

  RegisterRoomPolygon(room, polygons)    # без смены семантики
```

Кэш `Dictionary<ElementId, BoundaryWeight>` хранит **только** результат группового `Resolve`
для внешнего контура. `RoomHole` не кэшируется как свойство элемента: один `ElementId`
теоретически может встретиться в разных ролях петель; финальный вес зависит от роли петли.

Оптимальность:

- одна тесселляция на кривую (буфер после pass 1, без повторного `Tessellate`);
- на дырах нет `GetModelGroup` / разбора маркеров;
- критерий дыры совпадает с нормализацией полигона (max area), без отдельной эвристики CW
  до `RegisterRoomPolygon`.

## Правила веса (сводка)

1. Элемент `null` / `InvalidElementId` → `Invisible` (в т.ч. на дыре).
2. Дыра + `IsElementVisibleInView` → `RoomHole` (игнорирует «Группу модели»).
3. Дыра + невидим → `Invisible`.
4. Внешний контур → как сейчас по видимости + «Группа модели»; «Колонны монолитные» →
   `Auxiliary` (не отдельный вес).

`Invisible` по-прежнему смешивает «невидим» и «видим, но группа не опознана» на **внешнем**
контуре; на дыре видимый элемент с любой/без группы становится `RoomHole`, а не `Invisible`.

## Проверка

- `dotnet build -c Debug.R23`
- Ручной прогон Auto Dimension: помещение с колонной/шахтой-дырой — видимый элемент дыры
  даёт линии с весом `RoomHole`; скрытый на виде — поведение как у `Invisible` (длинный порог).

## Вне скоупа

- Геометрический (не по длине) отсев линий с весом `RoomHole`.
- Отдельные маркеры «Группы модели» для шахт.
- Изменения периметра / flood / `RoomBoundingFilter` beyond существующих вызовов
  `GetModelGroup` / `MatchesModelGroup` (константа `ColumnGroup` может остаться для чтения
  имени группы, если нужна где-то ещё; маппинг веса — только в `_groupRules`).
