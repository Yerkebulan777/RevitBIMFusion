# ClashWorksModule

Формат отчёта, работа с панелью, настройки и путь журнала описаны в руководстве. [Руководство ClashWorks](../Docs/ClashWorks.md)

## Импорт и запись статуса

- `ClashReportReader` читает Revit Element ID и сопоставляет колонки. `MarkResolved` заново ищет строку по проверке, группе и содержимому остальных ячеек. Ячейка статуса должна совпасть с колонкой заголовка с учётом `colspan`. Таблицы с `rowspan` доступны только для чтения. Меняйте только байты ячейки статуса под блокировкой `<отчёт>.lock` и сверяйте SHA-256 файла перед заменой. [ClashReportReader](Core/ClashReportReader.cs)
- Панель запрашивает уровни и системы через `ExternalEvent`. Сортируйте строки по уровню и подгруппе до группировки WPF. Тогда при обновлении фильтра группы добавляются по порядку. [ClashReviewPane](Ui/ClashReviewPane.xaml.cs), [ClashListPlacementHandler](Revit/ClashListPlacementHandler.cs)
- Импорт группирует ID по модели через `ClashIssue.FindLinkElements`. Импорт и зум используют общий фоновый поиск связей. Перед фиксацией подключения убедитесь, что в модели есть не менее половины ID для этой связи при импорте или ID выбранного элемента при зуме. [ClashReviewPane](Ui/ClashReviewPane.xaml.cs), [ClashFocusHandler](Revit/ClashFocusHandler.cs)

## Вид проверки

- Хост регистрирует док-панель при интерактивном запуске. Команда открывает её через `GetDockablePane`. `ClashFocusHandler` выполняет операции с моделью через `ExternalEvent` и использует общий с экспортом выбор 3D-вида. `ClashSectionBoxMath` считает рамку по пересечению тел, пересечению AABB, зазору или локальному элементу. [ClashFocusHandler](Revit/ClashFocusHandler.cs), [ClashReviewView](Revit/ClashReviewView.cs), [ClashSectionBoxMath](Core/ClashSectionBoxMath.cs)
- `ClashReviewSession` разрешает запись после успешного показа этой строки на активном виде проверки. После записи сессия ставит возврат и закрытие служебной вкладки в очередь нужного проекта. Для локальных элементов сохраняйте прозрачность 1%, поскольку Revit трактует 0% как отсутствие переопределения. [ClashReviewSession](Core/ClashReviewSession.cs), [ClashElementColorizer](Revit/ClashElementColorizer.cs)

## Задания и отверстия

- Предпросмотр работает без модального диалога. Передавайте стадию служебного вида явно при предпросмотре и размещении. Преобразуйте тело, включая изоляцию, в оси отверстия перед измерением габарита. [ClashFocusHandler](Revit/ClashFocusHandler.cs), [ClashOpeningGeometry](Revit/ClashOpeningGeometry.cs), [ClashGeometryBounds](Revit/ClashGeometryBounds.cs)
- `ClashOpeningSearch` читает кандидатов сначала по метке, затем по геометрии. Для задания без метки учитывайте активный вариант дизайна и стадию. `ClashOpeningDecision` предпочитает покрывающего кандидата ближайшему для объединения. Существующий экземпляр обновляется в своём семействе. Метки пар хранятся в ExtensibleStorage через `ClashStorage`. [ClashOpeningSearch](Revit/ClashOpeningSearch.cs), [ClashOpeningDecision](Core/ClashOpeningDecision.cs), [ClashOpeningTask](Revit/ClashOpeningTask.cs)
- `AlreadyCurrent` включает `ResolveOnly`, когда сессия разрешает запись. Если элемент изменился после предпросмотра, пересчитайте план и дождитесь нового нажатия. `ResolveNow` записывает статус независимо от автоотметки. При размещении проверяйте габарит и положение после регенерации в той же транзакции. [ClashOpeningTask](Revit/ClashOpeningTask.cs)

## Диагностика и тесты

- `ClashLog` переключает общий журнал на модель при импорте, записи статуса и обработке запросов показа и размещения. Оставляйте его открытым между запросами. Пишите `opening plan` для плана и одну строку на результат операции. Исключение и `ClashOpeningException.Details` логируйте на границе обработчика. [ClashLog](Core/ClashLog.cs), [ClashFocusHandler](Revit/ClashFocusHandler.cs)
- Проверяйте чистую логику отчёта, группировки, сессии и проёмов без Revit. [AutoDimensionModule.Tests](../AutoDimensionModule.Tests/)
