# Domain Context

## AutoDimension perimeter

**Perimeter analysis** — единый результат обработки элементов активного плана: выбранные наружные элементы, semantic shell, exterior evidence и диагностика.

**Exterior evidence** — сведения о том, какая сторона геометрии связана с наружной flood-fill областью. В production при нулевом grid-голосовании сохраняется centroid fallback.

**Perimeter shell** — упорядоченный замкнутый набор source-tagged рёбер внешнего topology-цикла. Shell хранит provenance исходных Revit elements, но не зависит от Revit API.

**Facade contour** — замкнутая последовательность линий по наружным фасадным граням. Для кривой стены она аппроксимируется локально смещёнными хордами.

**Axis contour** — замкнутый contour по осям perimeter shell, используемый как debug fallback.

**Revit adapter** — module, который извлекает `Element`, `Curve`, `Wall.Id` и facade evidence из Revit API и преобразует semantic geometry обратно в Revit `Line`.

**Production perimeter dimensions** — размерные цепочки только по прямолинейным стенам. Их сторона определяется grid evidence и centroid fallback; topology не является обязательным источником.
