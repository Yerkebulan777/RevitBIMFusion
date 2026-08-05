# Facade extend then tip-stitch (arc/column hang ignore)

## Цель

TEST_AR2_M3: дуга **5375771** и колонна-T **5231296** не рисовать красным; разрыв ~4000 мм у дуги закрыть продлением **прямых чёрных** осей до пересечения; затем tip-stitch (ray) как доп. проверка.

## Пайплайн

```text
Close
  → если FailureReason:
       TryStitch(blackStraightSources, FacadeExtendMaxMm, blackIds)  // без дуги/колонн
  → если всё ещё FailureReason:
       TryStitch(nonDropped, ContourRayMaxExtensionMm, blackIds)     // как сейчас
  → HangLines: исключить SourceId колонн и SourceId с ≥2 merged-сегментами (дуга)
```

`blackStraight` = merged sources с id из чёрных Edges Close, не колонна, не дуга (count≥2).

## Порог

`ContourFacadeExtendMaxMm = 5000` (чуть выше ~4000 у дуги). Обычный conjugacy/ray без изменений.

## Вне scope

- Merge дуговых хорд
- Комнаты
