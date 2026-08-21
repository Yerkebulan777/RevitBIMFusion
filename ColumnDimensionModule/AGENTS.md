# ColumnDimensionModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/ColumnDimension.md`](../Docs/ColumnDimension.md). Порт внешнего плагина «Образмерить колонны» (RibbonCITRUS, Revit 2019).

Пользовательская команда: образмеривание несущих колонн на активном плане. Ribbon-кнопка, **не** в Worker.

## Structure

| Path | Role |
|------|------|
| `Core/ColumnDimensionCoordinator.cs` | Оркестратор: проверка вида (FloorPlan/EngineeringPlan), сбор типов линейных размеров, диалог, сбор колонн, `TransactionGroup` «Образмерить колонны» + tmpTT-тип текста |
| `Core/ColumnDimensionOptions.cs` | Выбор пользователя из диалога (`DimensionVisibleInView`, ряды + отступы мм → футы через `UnitManager`) |
| `Core/ColumnDimensionResult.cs` | `Success` / `Cancelled` / `Failure(message)` |
| `Core/ColumnDimensionContext.cs` | Общие данные на запуск: `Grids`, `Options` (ComputeReferences), `MeasureTextTypeId`, `ViewScale` |
| `Services/ColumnDimensionService.cs` | Per-column отрисовка: две оси (HandOrientation / FacingOrientation), второй и первый ряды; сдвиг текста — `RevitUtils.Helpers.DimensionTextShiftHelper` |
| `Services/ColumnGeometryService.cs` | Габариты сечения из `GetSweptProfile()`; грани колонны по нормали — `RevitUtils.Helpers.DimensionHelper.GetColumnFaceReferences` |
| `Services/TextMeasureService.cs` | Замер ширины текста размера временной `TextNote` с `doc.Regenerate()` и кэшированием (ширина возвращается в модельных футах для сравнения с длиной линии размера: бумажная ширина `TextNote.Width` × `ViewScale`) |
| `Services/ColumnSelectionService.cs` | Видимые на виде / выбранные / `PickObjects` (отмена → null) |
| `Services/ColumnSelectionFilter.cs` | `ISelectionFilter`: только категория «Несущие колонны» (`OST_StructuralColumns`) |
| `Services/AlphanumComparatorFastString.cs` | Естественная сортировка имён типов размеров («1, 2, 10») |
| `Services/ColumnDimensionSettingsStore.cs` | XML настроек в `~/Documents/RevitBIMFusion/ColumnDimension/` (общий для всех версий Revit) |
| `Models/ColumnDimensionSettings.cs` | XML-модель настроек (по умолчанию: видимые, 700/1400 мм, ряды вкл) |
| `Ui/ColumnDimensionDialog.xaml(.cs)` | WPF-диалог: режим (видимые/выбранные), тип размера, отступы рядов |

## Cross-version (обязательные места)

- `Curve.Intersect`: устарел в 2025.4+, удалён в 2026 → `#if REVIT2026` новый overload `CurveIntersectResultOption.Simple`; `#elif REVIT2025` не-deprecated `Intersect(Curve, out IntersectionResultArray)` (dispose); иначе старый `Intersect(Curve)`.
- `ElementId.IntegerValue` удалён в 2026 → сравнение категории через `== new ElementId(BuiltInCategory.OST_StructuralColumns)` (ctor от `BuiltInCategory` есть во всех версиях; `new ElementId(long)` в 2019 отсутствует, `new ElementId(int)` устарел с 2024).
- `ViewType.StructuralPlan` удалён — вид плана проверяется как `ViewType.FloorPlan` или `ViewType.EngineeringPlan` (значение 115 оригинала).
- Текстовые параметры типа размера — имена `BuiltInParameter` (`TEXT_FONT`, `TEXT_SIZE`, `TEXT_STYLE_*`, `TEXT_WIDTH_SCALE`), не магические числа дизассемблера.
- Порт НЕ включает телеметрию оригинала (`PluginInfoCollector`) — внешняя DLL, в этом репозитории отсутствует.

## Entry

- Ribbon `ColumnDimensionCommand` (host) → `ColumnDimensionHandler` → `ColumnDimensionCoordinator.Execute(uidoc)`. Требуется активный план (`FloorPlan`/`EngineeringPlan`).
- Лог: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\COLDIM\{DocumentName} COLDIM.log`. Подробная диагностика сдвига текста (бумага vs модель, сравнение с длиной сегмента, пропуск средних сегментов, сбои API/транзакций).

## Декомпиляция

Исходник — дизассемблированный `ColumnDimensioner.dll` (Revit 2019). Перенесено поведение 1:1:
- `num8`/`num9` из `GetSweptProfile()` — габариты сечения вдоль X/Y семейства (обе размерные линии строятся длиной `num8`).
- Второй ряд: размер на гранях; первый ряд: размер + ссылка на первую пересекающую ось (перпендикулярная) из `grid[opt]`.
- Сдвиг текста при ширине > длины линии/сегмента: `DimensionTextShiftHelper` (концы вдоль `dimension.Curve` наружу; середина не трогается; размер без `Segments` — `Dimension.TextPosition`).
- Начало каждой операции — отдельная транзакция (как в оригинале): создание+move, замер ширины, сдвиг текста.
- Сбой создания размера второго ряда → колонна пропускается целиком (как `continue` оригинала).
- Временный тип текста `tmpTT` создаётся под оформление выбранного типа размера, в конце удаляется (сбой удаления не роняет результат — предупреждение).
