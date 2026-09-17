# Раскладка размерного текста

Устраняет наложения размерного текста на стены, колонны и соседние надписи.

Сессия — `DimensionTextLayoutSession`. Create TX запоминает цепочки; после Commit — snapshot и greedy (`LabelBatchLayout`); Apply TX пишет только смещённые `TextPosition`. Поиск не пишет в модель и не идёт внутри открытой транзакции.

```
TransactionGroup
  Create TX: DIM_LEADER → Policy → TryCreate
  Snapshot (после Commit)
  Solve (без TX)
  Apply TX: TextPosition
  Assimilate
```

Классификация: Fit / TerminalShort / InnerShort. Свободный Long остаётся штатно, без видимой выноски. H и V решаются в одном проходе. Greedy берёт первый свободный слот; если места нет — штатная позиция Create.

Выноски и откат группы — [`AutoDimension.md`](AutoDimension.md#критичные-требования-revit-api). Константы — `LabelLayoutConfig`.

## Габарит

Proxy из `TEXT_SIZE × scale`, без фактической строки. Продольный шаг W/2, поперечный 1,5H. `TextPosition` — низ середины глифа. Конфликт — AABB.

## Слоты

Сначала вдоль штатного ряда, затем поперечный.

- Только вдоль: минимум W, дальше шаг W/2.
- С поперечным: вдоль W/2, максимум W.

## Результат

Неразрешимые остаются на штатной позиции (Partial). Сбой записи `TextPosition` откатывает группу. В Debug рисуются AABB эталона коллизий, выбранные и отклонённые рамки; в Release debug-геометрия не создаётся.
