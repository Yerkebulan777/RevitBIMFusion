# ClashWorksModule

Порядок работы описан в [ClashWorks.md](../Docs/ClashWorks.md). Хост регистрирует панель при интерактивном запуске. Команда ленты открывает зарегистрированную панель через `GetDockablePane`.

- `Core/ClashReportReader` сопоставляет колонки Navisworks и читает только Revit Element ID. `Core/ClashHistory` хранит локальные статусы отдельно для каждого пути к отчёту. `Core/ClashReviewViewSelector` подбирает 3D-вид для показа коллизии (`3D_Navisworks` или содержащий `Navisworks` без учёта регистра). `Core/ClashLinkFilterName` формирует допустимое в Revit имя фильтра для элемента связи. Все четыре класса проверяются без Revit в `AutoDimensionModule.Tests`.
- `Ui/ClashReviewPane` отвечает за импорт, фильтрацию и выбор. `Revit/ClashFocusHandler` проверяет документ и изменяет секущую рамку через `ExternalEvent`. `Revit/ClashElementColorizer` окрашивает локальный элемент в зелёный цвет переопределением элемента и элемент связи в красный цвет через фильтр вида.
