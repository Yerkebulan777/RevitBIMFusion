# ClashWorksModule

Порядок работы описан в [ClashWorks.md](../Docs/ClashWorks.md). Хост регистрирует панель при интерактивном запуске. Команда ленты открывает зарегистрированную панель через `GetDockablePane`.

- `Core/ClashReportReader` сопоставляет колонки Navisworks и читает только Revit Element ID. `Core/ClashHistory` хранит локальные статусы отдельно для каждого пути к отчёту. Оба класса проверяются без Revit в `AutoDimensionModule.Tests`.
- `Ui/ClashReviewPane` отвечает за импорт, фильтрацию и выбор. `Revit/ClashFocusHandler` проверяет документ и изменяет секущую рамку через `ExternalEvent`.
