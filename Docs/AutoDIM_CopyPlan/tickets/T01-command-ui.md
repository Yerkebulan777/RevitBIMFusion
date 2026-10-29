# T01 — Команда и окно выбора целевых планов

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T00.

## Зачем

Нужна отдельная пользовательская операция, которая не запускает `AUTODIM → Run` и не изменяет настройки полного алгоритма.

## Инструкция агенту

1. В `AUTODIM` pulldown добавить `Copy to Floors` (русская подсказка «Копировать размеры на этажи») после `Run`/`Settings` через текущие `AddPushButton` patterns.
2. Добавить отдельный dispatched command с существующими `[Transaction(TransactionMode.Manual)]` и `RevitApplicationCommand<T>`; зарегистрировать новый handler в `AppServices.ResolveHandlerType`.
3. Handler проверяет активный source (`DimensionBatch.GetViewValidationError`, **не dependent**), подготавливает **только DTO списка** остальных архитектурных `FloorPlan` в Project North, у которых есть `GenLevel`, уровень отличается от source и вид не dependent/template.
4. Открыть **модальное WPF-окно** по стилю `DimensionSettingsWindow`: список с чекбоксами, сортировка по Elevation → Level Name → View Name, поиск по имени, «Выбрать всё», «Снять всё», количество выбранных, `Copy`/`Cancel`. В тексте показать source view и объяснить, что частичные/неоднозначные цепочки будут пропущены.
5. Окно возвращает выбранные `ElementId`/простые ID. Любое чтение Revit документа и выполнение алгоритма делаются **после закрытия окна в handler**, не в `Click` callback WPF. Перед записью ещё раз проверить IDs и жизненный цикл документа.
6. Перед запуском показать отдельный **итог preflight** (T05) с количеством `ready / already-present / skip` по видам и явным подтверждением `Применить` / `Отмена`; сам список видов можно подготовить в T01 на тестовых DTO, без включения создания до T09.
7. Сформировать контракт результата выбора: список идентификаторов целевых видов + идентификатор исходного вида + идентификатор открытого документа. Не хранить в WPF-модели живые `ViewPlan`, `Document` или `Reference`, не использовать `ExternalEvent`, если команда и модальное окно остаются в рамках синхронного `IExternalCommand`/handler.

## Затрагиваемые файлы

**Существующие:** `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`, `RevitBIMFusion/Commands/Dispatched/AutoDimensionCommand.cs`, `RevitBIMFusion/Infrastructure/AppServices.cs`; `RevitBIMFusion/Commands/AutoDimensionHandler.cs` — добавлять отдельный handler рядом, не менять `Run`.

**Новые (предложение):** `AutoDimensionModule/Ui/DimensionCopyWindow.xaml`, `.xaml.cs` и read-only row model.

## Риски и побочные эффекты

Открытый документ может смениться/закрыться, выбранный view удалён; Revit API из WPF event небезопасен; регистрация команды может сломать запуск ленты, если забыть `ResolveHandlerType`. **Эффект:** на данном тикете расчёт/создание размеров не выполнять.

## Приёмка

- [ ] Кнопка видна в `AUTODIM`; `Run` и `Settings` функционируют как раньше.
- [ ] `Cancel`, Esc, закрытие окна, пустой выбор не создают транзакций.
- [ ] Несовместимые виды не показываются, при закрытии документа команда безопасно завершается.

**Проверка в Revit:** R23 открыть модель с 3 уровнями, выбрать 2, закрыть окно/отменить; количество размеров не меняется.

## Отчёт

```text
Ticket: T01
Status: DONE (код) / Revit NOT RUN
Code impact: `RibbonPanelBuilder.Create` (единственный вызывающий Application.cs:32) и `AppServices.ResolveHandlerType` (единственный вызывающий
  HandlerRegistry.SetResolver): добавлены новые ветки, существующие не изменялись.
Changed files: RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs; RevitBIMFusion/Commands/Dispatched/AutoDimensionCommand.cs;
  RevitBIMFusion/Commands/AutoDimensionCopyHandler.cs (новый); RevitBIMFusion/Infrastructure/AppServices.cs;
  AutoDimensionModule/Ui/DimensionCopyWindow.xaml[.cs] (новые); AutoDimensionModule/Ui/DimensionCopyRows.cs (новый);
  AutoDimensionModule/Core/DimensionCopyCoordinator.cs (новый).
Implementation: В pulldown AUTODIM добавлена кнопка "Copy to Floors"; отдельный dispatched command (TransactionMode.Manual,
  RevitApplicationCommand<AutoDimensionCopyHandler>); handler проверяет источник (`DimensionBatch.GetViewValidationError` + не dependent)
  и собирает DTO-строки основных архитектурных планов других уровней (сортировка отметка -> уровень -> имя).
  Модальное окно в стиле Settings: чекбоксы, поиск, «Выбрать всё»/«Снять всё», счётчик, «Далее»/«Отмена» (Esc = IsCancel).
  Окно возвращает только `long` Id; чтение документа и транзакции — после закрытия окна в handler. Перед записью — preflight и отдельное
  подтверждение TaskDialog («Применить»/«Отмена»). Пустой выбор, отмена и закрытие окна транзакций не создают.
Risks / side effects: Команда зарегистрирована в ResolveHandlerType (иначе лента падала бы с "Unknown handler type"). Run и Settings не изменялись.
  Документ и исходный вид перепроверяются после модального окна.
Tests: `dotnet build RevitBIMFusion` Debug.R19/R23/R24/R25/R26 -warnaserror -> PASS (с -p:DeployAddin=false, без деплоя в AddIns).
Revit checks: R23, модель с 3 уровнями, выбрать 2, Cancel/закрытие — число размеров не менялось: NOT RUN.
Commit SHA: не закоммичено
Next ticket: T02
```
