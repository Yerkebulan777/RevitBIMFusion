# 01 — Подтверждать Apply через чистый модуль применения текста

- ID: 01. Статус: реализован; проверки и итог — в progress.md. Зависит от: нет.
- Приоритет: Important. Риск: medium.
- База: `Yerkebulan777/RevitBIMFusion`, `master@fcd6332d517791ef457828acbbc0e9fe8bc20d51`.

## Контекст

`LabelApply` определяет результат записи по ключам. `DimensionTextLayoutSession` отдельно сопоставляет компоненты и позиции, проверяет допуск и считает качество. Правило подтверждения пересекает seam: тесты записи существуют, а весь путь до `U/C/Unread` требует Revit session. Дефект текущего результата не утверждается.

Углубите существующий module `LabelApply`. Его interface должен проверять подтверждение целиком; Revit adapter оставляет только чтение и запись. Ожидаемый выигрыш: depth проверки, locality правил и leverage существующей геометрии. Владельца транзакции не менять.

## Разрешённые изменения

1. `AutoDimensionModule/Services/TextLayout/LabelApply.cs` — новый чистый вход; риск изменения оценки качества.
2. `AutoDimensionModule/Services/DimensionTextLayoutSession.cs` — передача снимков и callbacks; риск изменения порядка чтения.
3. `AutoDimensionModule.Tests/LabelApplyTests.cs` — тесты того же входа, который вызывает production.
4. `Docs/Architecture.md` — один пункт о владении подтверждением в «Внутренние модули AutoDIM».
5. `Docs/AutoDimension-TextLayout.md` — описание обратного чтения и строка ответственности `LabelApply`.

Другие файлы не менять. Новых файлов, DTO, зависимостей и записей `Compile Include` не требуется.

## Подтверждённые идентификаторы и зависимости

В `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`:

- `internal (int U, int C, int Unread) MeasureAppliedLayout(LabelLayoutResult result, LabelViewApplyResult applied)`.
- `private ConfirmedLabel[] ReadAppliedLabels(LabelLayoutResult result, LabelViewApplyResult applied)`.
- `private static ConfirmedLabel ReadAppliedPosition(PendingText pending, LabelCandidate chosen)`.
- `private readonly record struct ConfirmedLabel(LabelCandidate Placement, bool Applied, double MismatchMm, bool Unread)`.
- `_pending`: записи `PendingText` с полями `Snapshot`, `Dimension`, `Segment`, `Obstacles`.

Существующий `LabelApply.ApplyPlannedPositions(IReadOnlyList<LabelComponentPlan> plans, Func<string, LabelCandidate?> getSnapshot, Func<string, LabelCandidate, bool> tryWrite)` и `LabelApply.SummarizeResults(...)` оставить без изменений. Их вызывает в том числе `AutoDimensionModule/Services/TextLayout/LabelForecast.cs`.

Read-only зависимости:

- `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`: `RunDimensioningPipeline(...)` — единственный найденный production caller session-метода; подтверждение идёт после TX `Apply Dimension Text`.
- `AutoDimensionModule/Services/DimensionTextPositions.cs`: `internal static bool TryRead(Dimension dimension, DimensionSegment? segment, out XYZ position)`.
- `AutoDimensionModule/Services/TextLayout/LabelForecast.cs`: `internal static LabelCandidate WithActualPosition(LabelCandidate candidate, LabelPoint actual)`.
- `AutoDimensionModule/Services/TextLayout/LabelGeometry.cs`: `internal static int CountConflicts(IReadOnlyList<LabelCandidate> labels, Func<int, LabelCandidate, int> obstacleHits)` и `CountObstacleHits(...)`.
- `AutoDimensionModule/Services/TextLayout/LabelLayoutConfig.cs`: `ApplyTolerance = 1e-4`, в футах.
- `AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs`: `LabelCandidate`, `LabelPoint`, `LabelLayoutResult`, `LabelComponentPlan`, `LabelViewApplyResult`, `LabelApplyStatus`.
- `RevitUtils/Helpers/UnitManager.cs`: `public static double FootToMm(double length, int baseValue = 3)`; умножение на `12.0 * 25.4`, затем `Math.Round`. Этот файл не использует Revit API.
- `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`: уже подключены `UnitManager.cs` и `Label*.cs`.
- `AutoDimensionModule/Core/PlanVerification.cs`: потребляет готовые числа; не менять.

Граф GitNexus на базе устарел и выдавал посторонние связи. Эти usages проверены исходниками. Исполнитель обновляет индекс и выполняет impact перед редактированием.

## Новый вход

Следующий идентификатор **НОВЫЙ**, а не существующий факт. Добавьте его в существующий `internal static class LabelApply`, namespace `AutoDimensionModule.Services.TextLayout`:

```csharp
internal static (int U, int C, int Unread) MeasureAppliedLayout(
    IReadOnlyList<LabelCandidate> snapshots,
    LabelLayoutResult result,
    LabelViewApplyResult applied,
    Func<int, LabelPoint?> readPosition,
    Func<int, LabelCandidate, int> obstacleHits)
```

`readPosition(i) == null` означает прежний отказ `DimensionTextPositions.TryRead`. Callback не меняет модель. Индекс обоих callbacks относится к исходному порядку `snapshots`.

## Задачи

1. Сверьте перечисленные символы и их usages с базой; выполните GitNexus impact для изменяемых существующих методов.
2. Перенесите private `ConfirmedLabel` из `DimensionTextLayoutSession` в `LabelApply` с теми же полями.
3. Добавьте `LabelApply.MeasureAppliedLayout(...)` с указанной формой входа.
4. Соберите применённые ключи в `HashSet<string>` с `StringComparer.Ordinal`.
5. Обойдите Plans/Components до минимума их размеров; добавляйте ключи плана только при `!applied.AbortTransaction` и статусе `AppliedValidated`.
6. Обойдите все `snapshots` по индексам без раннего выхода.
7. Возьмите `chosen` из `result.Placements[i]`, если индекс существует; иначе используйте `null`.
8. Передайте в подтверждение кандидата `chosen ?? snapshots[i]`.
9. Вызовите `readPosition(i)` ровно один раз, включая неподвижные, неприменённые и нечитаемые подписи.
10. При `null` сохраните выбранную геометрию, `MismatchMm = 0`, `Unread = true`.
11. При расстоянии не больше `ApplyTolerance` сохраните выбранную геометрию, `MismatchMm = 0`, `Unread = false`.
12. При большем расстоянии вызовите `LabelForecast.WithActualPosition`; получите `MismatchMm` через существующий `UnitManager.FootToMm(distance)`.
13. Определите `Applied` через ключ **snapshot** и `chosen is not null`.
14. Завершите все чтения до первого подсчёта конфликтов или препятствий.
15. Получите `C` через существующий `LabelGeometry.CountConflicts` по подтверждённой геометрии и переданному `obstacleHits`.
16. Получите `U` как число записей с `!Applied || MismatchMm > 0 || Unread`; каждая запись учитывается один раз.
17. Получите `Unread` как число записей с соответствующим флагом и верните `(U, C, Unread)`.
18. Сохраните сигнатуру `DimensionTextLayoutSession.MeasureAppliedLayout(...)`; замените её тело передачей снимков `_pending.ConvertAll(static p => p.Snapshot)` и двух callbacks в новый вход. Полученный `List<LabelCandidate>` соответствует `IReadOnlyList<LabelCandidate>` нового входа.
19. В callback чтения вызовите `DimensionTextPositions.TryRead` для `_pending[i].Dimension`/`Segment`; верните `LabelPoint(actual.X, actual.Y)` либо `null`.
20. В callback препятствий вызовите `LabelGeometry.CountObstacleHits(candidate.Frame, _pending[i].Obstacles.Frames)`.
21. Удалите из session прежние private `ReadAppliedLabels` и `ReadAppliedPosition` после переноса правил.
22. Добавьте перечисленные ниже тесты в `AutoDimensionModule.Tests/LabelApplyTests.cs`, используя существующий helper `Candidate(...)`.
23. Обновите только указанные фрагменты `Docs/Architecture.md` и `Docs/AutoDimension-TextLayout.md`.
24. Выполните автоматические и ручные проверки, затем передайте diff reviewer.

Не объединяйте запись и подтверждение в одну фазу. Ветку внутри допуска проверяйте по исходному chosen, а не по фактической рамке. Не заменяйте округлённое `MismatchMm` логическим флагом. Не добавляйте исключений для несовпавших размеров коллекций: прежние ограниченные обходы сохраняются.

## Автоматические сценарии

Все новые тесты вызывают `LabelApply.MeasureAppliedLayout`. Для простых рамок используйте `hasLeader: false`, разнесите неконфликтующие подписи. Обозначения: `t = LabelLayoutConfig.ApplyTolerance`, результат — `(U,C,Unread)`.

| Сценарий                                                                                   | Ожидание                                                                 |
| ------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------ |
| Нет snapshots                                                                              | `(0,0,0)`; callbacks не вызваны                                          |
| Две подписи: успешный `ApplyPlannedPositions`, затем совпавшие фактические позиции         | `(0,0,0)`; запись по ключам, чтение `[0,1]`                              |
| Одна применённая подпись, отклонение `0`, `0.5*t`, `t`                                     | `(0,0,0)`; obstacle callback получает исходную геометрию chosen          |
| Одна применённая подпись, отклонение `2*t`                                                 | `(1,0,0)`; Frame/Elbow/End сдвинуты, Origin сохранён                     |
| Две применённые подписи; первая не прочитана, вторая прочитана                             | `(1,0,1)`; чтение `[0,1]` до первого obstacle callback                   |
| План `[chosenA,null]`, Apply вернул NotApplied и UnresolvedCount=1                         | `(2,0,0)`; обе подписи не подтверждены; для второй используется snapshot |
| Одна подпись; отдельно AbortTransaction, отсутствующий компонент, NotApplied, ApplyFailure | В каждом случае чтение выполнено, `(1,0,0)`                              |
| Snapshots `[b,a]`, ключи планов `[a,b]`, placements в порядке snapshots                    | `(0,0,0)`; чтение `[0,1]`; ключи сравниваются ordinal                    |
| Две применённые рамки из `(0,0)` и `(10,0)`; вторая фактически попала в первую             | `(1,1,0)` при нуле препятствий                                           |
| Одна применённая подпись не прочитана; obstacle callback возвращает 2                      | `(1,2,1)`; callback получает chosen                                      |
| Два snapshots, один placement, один план, два компонента                                   | `(1,0,0)`; лишний компонент игнорируется, оба snapshots прочитаны        |

Существующие `LabelForecastTests`, `LabelGeometryTests`, `PlanCompletionTests`, `PlanVerificationTests` должны пройти без изменения своих ожиданий.

Из корня репозитория, PowerShell:

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
foreach ($flavor in @('Debug','Release')) {
    foreach ($target in @('R19','R23','R24','R25','R26')) {
        dotnet build -c "$flavor.$target" -warnaserror -p:DeployAddin=false -p:DeployRevitAddin=false -p:BuildMsi=false
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $flavor.$target" }
    }
}
```

## Ограничения и STOP

Меняйте только пять разрешённых файлов. Сохраните имена существующих входов. Не добавляйте зависимости, DTO, форматирование посторонних строк, collectors, `async`, `Task.Run`, `Transaction`, `Regenerate` или Revit handles в чистый module. Сохраните `TransactionGroup`, rollback, `Assimilate` и порядок Creation/Apply у координатора. Не меняйте статические пороги и ADR.

Цели: Debug/Release.R19/R23/R24/R25/R26, net47/net48/net8.0-windows. Координаты остаются в футах; преобразование mm — только существующим `UnitManager`. Версионные особенности чтения одиночных и сегментных размеров остаются в adapter.

Идентификатор не найден, новый идентификатор уже существует, код отличается от описания или сборка падает после правильного diff — STOP и запись причины в `tasks/02-architecture-depth/progress.md` основным агентом. Не импровизировать и не чинить другие файлы. Отсутствие Revit/контрольной модели фиксируется как непроверенная ручная часть.

## DoD

- Production session и новые тесты вызывают один `LabelApply.MeasureAppliedLayout`.
- В session отсутствуют `ConfirmedLabel`, `ReadAppliedLabels`, `ReadAppliedPosition`.
- В session-методе нет обхода Plans/Components, выбора chosen, проверки допуска, `WithActualPosition`, `CountConflicts` и подсчёта U/Unread.
- Порядок callbacks, округление, geometry fallback и границы обходов подтверждены тестами.
- `ApplyPlannedPositions`, `SummarizeResults`, геометрические функции, reader и координатор не изменены.
- Проходят все тесты и десять сборок; изменения ограничены пятью файлами.
- Выполнено сравнение с базовым прогоном Revit; недоступный сценарий записан отдельно и не объявлен PASS.

## Субагенты

Передайте полный текст этого билета вместе с одним из следующих заданий. Только основной агент обновляет progress.

- **Explorer.** «Проверь базу fcd6332 и все сигнатуры этого билета. Прочитай `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`, `AutoDimensionModule/Services/TextLayout/LabelApply.cs`, `AutoDimensionModule/Services/TextLayout/LabelForecast.cs`, `AutoDimensionModule/Services/TextLayout/LabelGeometry.cs`, `AutoDimensionModule/Services/TextLayout/LabelLayoutConfig.cs`, `AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs`, `RevitUtils/Helpers/UnitManager.cs`, `AutoDimensionModule.Tests/LabelApplyTests.cs` и `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`. Подтверди callers, единицы, порядок чтения, границы обходов и подключение файлов к тестам. Ничего не меняй. Верни MATCH либо DRIFT, точные сигнатуры и максимум 15 строк пояснения».
- **Implementer.** «Реализуй включённый билет 01. Владение: только `AutoDimensionModule/Services/TextLayout/LabelApply.cs`, `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`, `AutoDimensionModule.Tests/LabelApplyTests.cs`, `Docs/Architecture.md`, `Docs/AutoDimension-TextLayout.md`. Ты работаешь не один: не откатывай чужие изменения. Следуй шагам и STOP; верни изменённые сигнатуры, результаты тестов/сборок и блокеры, без полных файлов».
- **Reviewer.** «Проверь diff билета 01 в `AutoDimensionModule/Services/TextLayout/LabelApply.cs`, `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`, `AutoDimensionModule.Tests/LabelApplyTests.cs`, `Docs/Architecture.md`, `Docs/AutoDimension-TextLayout.md` по всем пунктам DoD включённого билета. Особенно проверь чтение всех snapshots до CountConflicts, ключ snapshot, округление и геометрию внутри допуска. Ничего не меняй. Верни PASS либо FAIL, точные места и не более 10 замечаний».

Вне объёма: новый алгоритм раскладки, изменение прогноза, исправление чисел качества, новые настройки, `PlanVerification.CompleteRun`, выбор связей.

## Проверка в Revit

1. До правки получите у Владелца контрольную копию RVT: FloorPlan с GenLevel, Architectural, Project North; обычные и перемещаемые подписи. Если модели нет, запишите блокер вместо выдуманного результата.
2. На базовом add-in запишите настройки H/V и этапов; выполните `AUTODIM → Run` на выбранном плане. Сохраните журнал `Documents/RevitBIMFusion/Logs/DIM/{RevitFileName} DIM.log` и строку `Quality after Apply: U ..., C ..., X ..., D ...` с полями unread. Не сохраняйте изменения в контрольный RVT.
3. Закройте Revit. Соберите/разверните новый хост для выбранной версии по корневому AGENTS и перезапустите Revit.
4. Откройте тот же исходный контрольный RVT с теми же настройками и выполните Run на том же плане. Ожидание: те же численные поля качества, результат команды, размеры, позиции текста и выноски; новых ошибок нет.
5. При наличии воспроизводимого Partial повторите сравнение. Ожидание: тот же Partial и числа качества. Если такой модели нет, отметьте `NOT RUN`; этот отказ покрывают чистые тесты, ручной отказ искусственно не создавайте.
6. Сравнивайте содержимое, а не время журнала и вновь выделенные ElementId. Запишите версию Revit, модель и результаты в progress; восстановите изменённые для проверки настройки.
