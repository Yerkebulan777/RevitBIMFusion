# T09 — Интеграция, замеры и документация

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T01–T08.

## Зачем

Функция считается завершённой только если сценарий UI → сопоставление → создание → повторный запуск доказан на моделях, а текущие инструкции не вводят в заблуждение.

## Инструкция агенту

1. Проверить сценарий полностью от кнопки на ленте до итогового TaskDialog/лога. Сверить все критерии `03-ACCEPTANCE.md`.
2. Зафиксировать на 2–3 моделях: source counts, target created/skipped, ошибки API, длительности `capture`, `host-match`, `face-match`, `creation`. Для больших моделей включить профилирование без debug-геометрии, который может влиять на время.
3. Повторный запуск, отмена, непригодный вид, удалённый target, изменённая толщина стены, двусмысленные пары и fallback с потерей reference — обязательны. Для случая `Grid + Wall` проверить общий `Grid` на нескольких этажах одного документа и rejected references. Проверить, что существующий `AUTODIM → Run` на целевом виде по-прежнему работает с его прежней политикой замены размеров.
4. В итоговом отчёте перечислить **по каждому тикету**: затронутые файлы, что сделано, что не сделано, ссылки на тесты, PASS/FAIL/NOT RUN, Revit version, risk/side effects и SHA. Тикеты закрывать только по их чеклистам; не подменять отсутствующий Revit-прогон xUnit-моками.
5. Обновить `Docs/AutoDimension.md`: новый пункт меню, как выбрать виды, какие элементы поддерживаются, что означает partial, правило конфликтов, повторный запуск, взаимодействие с последующим `Run`; внести точечные правки `AutoDimensionModule/AGENTS.md` и `RevitBIMFusion/AGENTS.md`.
6. Перед merge — повторный GitNexus `detect_changes`, полный `dotnet test`, матрица сборок, review diff на несвязанный рефакторинг. Зафиксировать SHA и короткий отчёт/таблицу кейсов.

## Затрагиваемые файлы

**Существующие:** `Docs/AutoDimension.md`, `AutoDimensionModule/AGENTS.md`, `RevitBIMFusion/AGENTS.md`; любые source/test файлы, изменённые T01–T08, — **только точечные исправления обнаруженных ошибок**. Новых модулей/переписывания pipeline не добавлять.

## Риски и побочные эффекты

На реальных моделях могут всплыть family references, stacked/curved walls, view-dependent annotation crop. Если MVP не поддерживает их — явно документировать ограничение вместо ненадёжного расширения в последний момент. **Эффект:** обновлённый интерфейс и документация, без вмешательства в старый `Run`.

## Приёмка

- [ ] Нет необъяснимых «успехов» при потерянных refs/segments.
- [ ] Полная матрица R01–R16 имеет результаты PASS/FAIL/NOT RUN и логи.
- [ ] Повтор не дублирует, чужие и исходные размеры сохраняются.
- [ ] Документы, код и журнал соответствуют друг другу.

**Проверка в Revit:** вручную провести типовой happy path на R23, затем R19/R26 smoke; сохранить/открыть RVT, проверить source/target и повторное копирование.

## Дополнительные улучшения (отдельные тикеты после MVP)

- **[Optional improvement]** Копирование ручных `TextPosition`, `Prefix`, `Suffix`, leader без изменения refs/line. **Файлы:** `DimensionTextPositions.cs`, новый сервис копирования текста; **риск:** сегментные текстовые свойства могут быть read-only/недопустимыми в отдельных версиях Revit; **эффект:** более визуально похожий размер.
- **[Optional improvement]** Поддержка сдвинутых/повёрнутых планов через явно заданный пользователем transform. **Файлы:** новый matcher, DTO, UI; **риск:** ложная трансформация привязок; **эффект:** нетиповые этажи.
- **[Optional improvement]** Диагностический preview с подсветкой неопределённых стен, затем поддержка curved/linked hosts. **Файлы:** отдельная UI/геометрическая ветка; **риск:** сложная новая семантика Revit references; **эффект:** больший охват.

## Отчёт

```text
Ticket: T09
Status: NOT DONE (end-to-end в Revit не выполнен); код и документация готовы
Code impact: Повторный GitNexus `detect-changes --scope all` -> "8 files, 12 symbols; affected processes: 8; risk level: high". Причина high:
  изменены `AppServices.ResolveHandlerType` (+1 case), `RibbonPanelBuilder.Create` (+1 кнопка) и сдвинуты строки `ExistingLinearDimensionPolicy`
  (`DeleteReplaceableDimensions` попал в список как изменённый символ). Поведение политики не менялось.
Changed files: Docs/AutoDimension.md (раздел «Перенос размеров на этажи»), AutoDimensionModule/AGENTS.md (лента + строка «Перенос»),
  RevitBIMFusion/AGENTS.md (pulldown AUTODIM).
Implementation: Сквозной сценарий реализован: кнопка -> окно выбора видов -> preflight -> подтверждение -> строгие транзакции -> TaskDialog и лог
  `Logs/DIM`. Меню, поддерживаемые элементы, partial/skip, правила конфликтов, повторный запуск и взаимодействие с последующим Run описаны
  в Docs/AutoDimension.md. Замеры capture/match/face/creation на моделях не снимались.
Risks / side effects: Family references, stacked/curved walls, annotation crop дают `unsupported`/skip, а не приблизительное копирование.
  Старый Run/Settings не изменялись.
Tests: dotnet test -> 2219 PASS / 3 pre-existing FAIL (см. T08); сборки R19–R26 -warnaserror -> PASS.
Revit checks: R01–R16 — NOT RUN. Без прогона R23 (и smoke R19/R26) тикет не закрывается.
Commit SHA: не закоммичено
Next ticket: — (блокер: Revit-проверка на моделях)
```
