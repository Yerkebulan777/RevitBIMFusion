# Tip-stitch ray meeting (intersection within ContourRayMaxExtensionMm)

## Цель

HITL **A**: полное чёрное кольцо на TEST_AR2_M3, включая hang **5231296**. Tip-stitch дополняется стыком по пересечению supporting lines в ±ray, когда tip↔tip > ray.

## Пайплайн

Без изменений: `Close` → при `FailureReason` → `TryStitch(..., blackStartIds, minTurnSin)`.

## Кандидат

На шаге от `currentEnd` / при `CloseRing`:

1. Tip: евклид ≤ ray → midpoint (как сейчас).
2. Ray: `|sin| ≥ MinTurnSin`, `LineIntersection`, оба параметра в band ±ray, hit в пределах ray от текущего торца и от nearer tip кандидата → стык = hit; стоимость = max(dist торец→hit, tip→hit).
3. Мин. стоимость ≤ ray; иначе стоп / null.

## Тесты

- Регрессия существующих tip-stitch.
- tip↔tip > ray, пересечение в ray у обоих торцов → кольцо.
- tip и пересечение за ray → null.

## Вне scope

- Правки `WallContourRayCloser.Close`
- Arrangement revival
- Комнаты
