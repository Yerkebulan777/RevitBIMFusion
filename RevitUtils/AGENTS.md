# RevitUtils

Хелперы Revit API 2019–2026 без состояния: модули зовут их, а не сырой API. Планарная математика — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Перед новым кодом проверьте `RevitExtensions`; правила обёрток — [STYLEGUIDE](../STYLEGUIDE.md#wrapper-methods).

Код без вызовов здесь сохраняется на будущее: метод или класс удаляется только по прямой просьбе пользователя, даже если ревью называет его мёртвым.

## Frozen zone

- **Хелпер, который вызывает авторазмер,** правится на месте вместе с вызывающим кодом, без `[Obsolete]`. Имена — по [словарю](../GLOSSARY.md#autodim): нормаль сдвига — `ShiftNormal`.
- **Остальное заморожено:** файлы не удаляются, классы без внешних вызовов не трогаются, переименование — только с `[Obsolete]` и shim.
- Намеренно не используются: `CategoryHelper`, `ClashHelper`, `ElementTypeHelper`, `FamilyLoadOptions`, `ParameterHelper`, `RevitWorksetHelper`, `ScheduleHelper`, `SolidHelper`, `WallFaceReferenceHelper`.

## Нюансы

- **`AssemblyResolver`** — до `AppServices.Initialize()`. Библиотеки PDF загружаются перед печатью, а не при старте Revit.
- **Связи.** `ManageDocumentLinks` — только для Worker на отсоединённой модели: он удаляет незагруженные и лишние по разделу связи. В модели пользователя допустимо только `RemoveDetachedAndDuplicateLinks`. Правила отбора без Revit — `LinkRules`, `LinkFileRules`.
- **`ElementIdHelper`** — `int` до Revit 2023, `long` с 2024. Id из внешнего файла создавайте через `TryCreate`.
- **`ViewHelper`** — открытые окна берите через `using` с `OpenViewWindows`: он освобождает хендлы. `GetOrCreateNavisworksView` создаёт вид ClashWorks `3DNavisView` (на копии вида Navisworks все скрытые 3D-элементы показываются); 3D-экспорт берёт только вид Navisworks (`FindNavisworksView`), без него создаёт его на время экспорта; шаблон Navisworks (`FindNavisworksViewTemplate`), если он есть, получают и новый, и существующий вид.
- **Текст размеров** (`DimensionHelper`, `TextShiftHelper`) — [ограничения API](../Docs/AutoDimension.md#критично-revit-api-раскладки-текста).
- **`RevitDialogMonitor`** через 3 с нажимает безопасную кнопку; неоднозначный диалог не трогает.

## Печать PDF

Алгоритм — [Export](../Docs/Export.md#pdf). `SheetPrintHelper` готовит лист (одна транзакция скрывает элементы за штампом) и печатает его. `PrintPreparedTitleBlockToFile` вызывается сразу после основного прохода на том же активном листе. Первый проход штамп не трогает: от его угла считаются закладки и сдвиг наложения. Оба возвращают `SheetPrintOutcome`, скрытие снимает `RestoreHiddenElements`.
