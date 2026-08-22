# Образмеривание колонн (ColumnDimensionModule)

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Модуль: [`ColumnDimensionModule/AGENTS.md`](../ColumnDimensionModule/AGENTS.md).

Интерактивная ribbon-команда для образмеривания несущих колонн на активном плане этажа или несущих конструкций (Revit 2019–2026).

---

## Архитектура пайплайна

```
ColumnDimensionCommand (Ribbon)
  └── ColumnDimensionHandler
        └── ColumnDimensionCoordinator.Execute()
              ├── 1. Проверка вида (FloorPlan / EngineeringPlan)
              ├── 2. Сбор Linear DimensionTypes
              ├── 3. Диалог настроек (WPF ColumnDimensionDialog)
              ├── 4. Сбор несущих колонн (ColumnSelectionService)
              └── 5. TransactionGroup «Образмерить колонны»
                    ├── Создание временного типа текста tmpTT под стиль размера
                    ├── ColumnDimensionService.DimensionColumn() [для каждой колонны]
                    │     ├── Габариты сечения профиля (ColumnGeometryService)
                    │     ├── Ось HandOrientation (второй ряд + первый ряд с Grid)
                    │     ├── Ось FacingOrientation (второй ряд + первый ряд с Grid)
                    │     └── Сдвиг переполняющего текста (DimensionTextShiftHelper)
                    │           └── Замер модельной ширины (TextMeasureService: TextNote.Width × ViewScale)
                    ├── Удаление временного типа текста tmpTT
                    └── Commit TransactionGroup
```

---

## Пошаговый алгоритм

### 1. Проверка вида и сбор типов размеров
* Команда допустима только на планах (`ViewType.FloorPlan` или `ViewType.EngineeringPlan`).
* Собираются все типы линейных размеров документа (`DimensionType.StyleType == DimensionStyleType.Linear`), отсортированные по алфавитно-цифровому порядку (`AlphanumComparatorFastString`).

### 2. Пользовательский диалог и настройки
* Диалог [`ColumnDimensionDialog`](../ColumnDimensionModule/Ui/ColumnDimensionDialog.xaml.cs) позволяет настроить:
  * Режим выбора: все видимые на виде / выбранные предварительно / ручной выбор рамочкой (`PickObjects`).
  * Тип размера из доступных в проекте.
  * Флаги включения первого ряда (с привязкой к оси Grid) и второго ряда (габарит колонны).
  * Отступы рядов от грани колонны в миллиметрах (по умолчанию 700 мм и 1400 мм).
* Настройки сохраняются в XML-файл `%USERPROFILE%\Documents\RevitBIMFusion\ColumnDimension\ColumnDimensionSettings.xml`.

### 3. Подготовка контекста и замера текста
* Создаётся временный тип текста `tmpTT` (`TextNoteType`), дублирующий параметры оформления выбранного типа размера (`TEXT_FONT`, `TEXT_SIZE`, `TEXT_STYLE_BOLD`, `TEXT_STYLE_ITALIC`, `TEXT_STYLE_UNDERLINE`, `TEXT_WIDTH_SCALE`).
* Собираются все координационные оси (`OST_Grids`) на активном виде.
* Инициализируется контекст [`ColumnDimensionContext`](../ColumnDimensionModule/Core/ColumnDimensionContext.cs).

### 4. Геометрия сечения колонны
* Габариты сечения колонны (`sizeX`, `sizeY`) извлекаются через [`ColumnGeometryService.GetProfileSize`](../ColumnDimensionModule/Services/ColumnGeometryService.cs) по контуру `GetSweptProfile()` семейства.
* Грани колонны извлекаются по нормалям к локальным направлениям `HandOrientation` и `FacingOrientation` (`VectorHelper.IsParallel` — `CrossProduct.IsAlmostEqualTo(XYZ.Zero)`).

### 5. Построение размерных линий
Для каждого из двух взаимно перпендикулярных направлений (`HandOrientation` и `FacingOrientation`):
1. **Второй ряд (габарит колонны):**
   * Создаётся размер на двух противоположных гранях колонны.
   * Размер смещается наружу в направлении нормали на величину `crossSize + SecondRowIndent`.
2. **Первый ряд (привязка к оси + габарит):**
   * Выполняется поиск первой координационной оси (`Grid`), параллельной грани колонны и пересекающей размерную линию.
   * Создаётся размерная цепочка, включающая грани колонны и найденную ось `Grid`.
   * Размер смещается наружу на величину `crossSize + FirstRowIndent`.

---

## Алгоритм сдвига размерного текста

Сдвиг подписей переполняющих размеров реализован в [`DimensionTextShiftHelper`](../RevitUtils/Helpers/DimensionTextShiftHelper.cs):

### 1. Замер ширины текста в модели (`TextMeasureService`)
1. Создаётся временное текстовое примечание `TextNote` с текстом значения размера внутри `SubTransaction`.
2. Измеряется ширина рамки `TextNote.Width` (в единицах листа / бумаги, feet).
3. **Перевод в координаты модели:** бумажная ширина умножается на масштаб вида:
   $$\text{ModelWidth} = \text{TextNote.Width} \times \text{ViewScale}$$
4. Результат кэшируется в `ConcurrentDictionary`. При сбое создания `TextNote` используется fallback-расчет по длине строки и `TEXT_SIZE × ViewScale`.

### 2. Условие переполнения
* Если $\text{ModelWidth} \le \text{SegmentLength}$ — текст помещается в сегмент и остаётся по центру.
* Если $\text{ModelWidth} > \text{SegmentLength}$ — текст переполняет сегмент и сдвигается наружу вдоль размерной линии.

### 3. Правила смещения текста
* **Одиночный размер / 1 сегмент:** сдвигается наружу вдоль размерной линии.
* **Цепочка из 2 сегментов:** оба крайних сегмента сдвигаются в противоположные стороны наружу от колонны.
* **Цепочка из 3 и более сегментов:** сдвигаются **только крайние сегменты** (`segments[0]` и `segments[^1]`); средние сегменты остаются без изменений.
* **Величина сдвига:**
  $$\text{Shift} = \frac{\text{SegmentLength}}{2} + \frac{\text{ModelWidth}}{2} + \text{ExtraGap}$$
  где $\text{ExtraGap} = 2\text{ мм} \times \text{ViewScale}$.

---

## Логирование и диагностика

Лог пишется в файл:
`%USERPROFILE%\Documents\RevitBIMFusion\Logs\COLDIM\{DocumentName} COLDIM.log`

Диагностические события:
* `Образмеривание: масштаб вида {Scale}, тип размера {Id}, тип текста {Id}`
* `Размер {Id}, {Target}, подпись «{Value}»: ширина текста {W} ft ({W_mm} мм) [<= | >] длина сегмента {L} ft ({L_mm} мм)`
* `Размер {Id}: средних сегментов {N} — по дизайну не сдвигаются, только крайние`
* `Размер {Id}: не удалось применить сдвиг текста: {Error}`
