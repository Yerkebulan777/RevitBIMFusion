# Пороги AutoDIM остаются статическими

`DimensionThresholds` — статические свойства, которые `DimensionAlgorithmSettings.ApplyThresholdValues` перезаписывает в начале каждого прогона. Передавать пороги значением (неизменяемый объект на прогон) решили не делать: около 110 чтений в ~30 файлах, в основном внутри статических функций (`BoundaryWeight`, `DimLineScore`, `PlanWallAxes`, `RoomMergePair`, `LabelLayoutConfig`), и почти все сигнатуры пришлось бы менять. Выигрыша почти нет: Revit выполняет один прогон за раз, а тесты читают умолчания — пороги меняет только `PairTextPackingTests` (try/finally). Снимок умолчаний безопасен: он берётся при инициализации `DimensionAlgorithmSettings`, раньше любого `ApplyThresholdValues`.

Параметры вида на прогон (секущая, типы H/V, `ShortCurveTolerance`) — не пороги: они передаются значением.
