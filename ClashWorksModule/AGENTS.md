# ClashWorksModule

Поведение, пороги, пути настроек — в [руководстве ClashWorks](../Docs/ClashWorks.md). Здесь — правила для кода.

## Жёсткие правила

- **Утверждённое поведение.** Список [«Правила коротко»](../Docs/ClashWorks.md#правила-коротко) утверждён пользователем. Меняйте его только по прямой просьбе, вместе со списком и тестами (`ClashOpeningDecisionTests`, `LinkFileRulesTests`) в одном коммите.
- **Одна реализация исправления.** Автоисправление исправляет коллизию тем же кодом, что и кнопка **Исправить** ([отличия режимов](../Docs/ClashWorks.md#автоматическое-исправление)).
  - Пару находит `TryResolveIssuePair`, план строит `ClashOpeningTask.BuildPlan`, применяет — только `ClashOpeningTask.ApplyPlan`, пару конструкций исправляет `ClashWallJoinTask.Execute`.
  - `Execute` и `ExecuteAutoFix` — оболочки; новое поведение вносите в общий код.
  - `ClashSingleFixPathTests` проверяет по тексту, откуда вызываются общие методы. Реализацию в обход них он не увидит: следите на ревью.
- **Без дублей методов.** Одна проверка или действие — один метод. Перед новым найдите существующий, повторённый блок выносите в общий.
- **Связи не выгружаются.** `RevitLinkType.Unload`, `UnloadLocally` и `LinkHelper.UnloadUnneededLinks` не вызываются: пользователь работает с этими связями, а без них отверстия не уменьшаются. `ClashLinksStayLoadedTests` видит только прямые вызовы внутри модуля. Удаление копий «отсоединено» и дублей — другое, намеренное действие.
- **Кнопки — после зума в зону.** Исправление и смена статуса требуют успешного зума `ClashFocusMode.ClashZone` (`ClashReviewSession`, `ClashReviewViewModel.IsAnyZoneZoomed`). **Пометить решённым** доступна сразу, если проверка всех слоёв строки подтвердила отсутствие пересечений. Пакет запускается после `IClashReviewHost.ConfirmAutoFix`.

## Устройство

Окно (`Ui/`) ставит запрос → `ClashFocusHandler` (`Revit/`) выполняет его в `ExternalEvent` → правила из `Core/` принимают решения без Revit API.

| Область          | Вход                                                                                                                           |
| ---------------- | ------------------------------------------------------------------------------------------------------------------------------ |
| Чтение и статусы | `ClashReportReader`, `ClashReportStatusWriter` (единственный, кто пишет в отчёт)                                               |
| Состояние окна   | `ClashReviewViewModel`, `ClashReviewActivity` (что выполняется), `ClashReviewHost`                                             |
| Связи            | `LinkHelper`, `LinkFileRules.Decide`                                                                                           |
| Показ            | `ClashReviewView`, `ClashElementColorizer`, `ClashNeighbourSearch`                                                             |
| Отверстия        | `ClashOpeningTask` → `ClashOpeningSearch` (что уже есть) → `ClashOpeningRules` (отказы) → `ClashOpeningDecision` (что сделать) |
| Семейства        | `ClashOpeningFamilies`, `ClashOpeningHostedFamily`                                                                             |
| Группы           | `ClashWallGroupSettings.Classify`, `ClashWallScanHandler.IsCut`                                                                |
| Пакет            | `ClashAutoFix` — одна коллизия за `ExternalEvent`                                                                              |
| Пара конструкций | `ClashWallJoinTask` → `ClashWallTrimTask` → `ClashWallProfileTask`                                                             |

## Важно при изменениях

- **Окно немодальное** и одно на сессию: при `ShowDialog` Revit не выполняет `ExternalEvent`. `Application.OnShutdown` закрывает его, пока окно Revit существует.
- **Файлы читаются и пишутся в `Task.Run`**, затем работа возвращается через `IClashReviewHost.Post`. Проверяйте `_closed` и `IsValidObject`: окно или модель могли закрыться.
- **Работу «в полёте»** меняйте методами `Begin…`/`End…` класса `ClashReviewActivity`. После передачи запроса хосту вызывайте `UpdateProgress`.
- **Запись статуса** меняет только байты ячейки под блокировкой `<отчёт>.lock` и отменяется, если файл изменился.
- **Новое правило отказа** добавляйте в `ClashOpeningRules` вместе со строкой в `ClashOpeningRulesTests`. Вид отказа — `ClashOpeningException.Kind`, а не текст: `Forbidden` ставит «Активн.», `NoIntersection` — решённую.
- **Нет данных — размер отверстия сохраняется**: незагруженная связь, неизмеримый или частично вошедший элемент (`ClashOpeningTask.Recheck`).
- **Типы семейств** читаются из файла только вне транзакции, поэтому план хранит имена типов, а не символы.
- **Прозрачность 1 %** у локальных элементов обязательна: 0 % Revit трактует как отсутствие переопределения.
- **Текущий вид** берите из `ActiveGraphicalView`: `ActiveView` бывает диспетчером проекта.
- **Неудавшийся откат профиля** (`ClashWallProfileTask.RollbackFailed`) запрещает менять стену до перезапуска Revit.
- **Журнал** (`ClashLog`) хранит `Information` и выше и остаётся открытым между запросами.
- **Тесты** без Revit: правила — таблицами на классах `Core/`, окно — через фейк `IClashReviewHost`.
