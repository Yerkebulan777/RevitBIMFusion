# 02 — Проверять выбор связей с фактическим результатом удаления

- ID: 02. Статус: реализован; проверки и итог — в progress.md. Зависит от: 01, только порядок выполнения.
- Приоритет: Important. Риск: high: правила управляют удалением Revit-элементов.
- База: `Yerkebulan777/RevitBIMFusion`, `master@fcd6332d517791ef457828acbbc0e9fe8bc20d51`.

> Адаптация от 2026-11-04 по решению Владельца: удаление незагруженной связи больше не создаёт пользовательское предупреждение ни при успехе, ни при отказе. Предупреждения invalid и весь журнал сохраняются. Это заменяет первоначальное требование сохранения Unloaded warning; база ниже описывает исходное состояние, а не завершённую реализацию.

## Контекст

В `LinkHelper` выбор keeper, фильтрация STR/ELE и предупреждения смешаны с чтением Revit и удалением. Внешний interface уже deep. Требуется внутренний seam, через который production и тесты проверяют всю последовательность решений с реальным результатом удаления. Правила и тесты должны использовать одни входы; меняется только явно согласованное предупреждение о незагруженной связи.

Это Revit-free прикладной module с синхронными callbacks, а не математически чистая функция: callback выполняет удаление. Не добавлять отдельный adapter всего Revit или общий движок правил.

## Разрешённые файлы

1. Изменить `RevitUtils/Helpers/LinkHelper.cs` — сохранить транзакцию, чтение, удаление и журнал; риск каскадных удалений и изменения предупреждений.
2. Создать `RevitUtils/Helpers/LinkRules.cs` — внутренние правила, без Autodesk/IO/logging.
3. Изменить `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` — подключить ровно один новый исходник.
4. Создать `AutoDimensionModule.Tests/LinkRulesTests.cs` — тесты решений и последовательности callbacks.
5. Изменить `Docs/Architecture.md` — кратко описать владение правилами и обратную связь удаления.
6. Изменить `RevitUtils/AGENTS.md` — описать удаление unloaded без пользовательского warning.
7. Изменить `Docs/BimPluginContract.md` — сохранить invalid warning, убрать обещание unloaded warning.
8. Изменить `CHANGELOG.md` — записать изменение в `[Unreleased]`.

Код прочих модулей, включая `CommonUtils`, `WorkerBridge` и XML-схемы, не менять. Отдельно согласованная очистка Markdown описана в README пакета и не расширяет область изменения C#. `Docs/Architecture.md` уже может содержать результат билета 01: сохранить его.

## Существующие символы и usages

Сохранить внешний вход дословно:

`public static IReadOnlyList<string> LinkHelper.ManageDocumentLinks(Document doc, string activeSection, ILogger? logger = null)`.

На исходной базе `fcd6332d517791ef457828acbbc0e9fe8bc20d51` в `RevitUtils/Helpers/LinkHelper.cs` существовали:

- `private static IReadOnlyList<ElementId> DeduplicateLinksByName(Document doc, ILogger? logger)`.
- `private static void HandleStrSectionLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)`.
- `private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)`.
- `private static void RemoveInvalidLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)`.
- `private static void DeleteUnloadedLink(Document doc, RevitLinkType linkType, string reason, List<string> warnings, ILogger? logger)`.
- `private static bool TryDeleteLink(Document doc, RevitLinkType linkType, string reason, ILogger? logger, LogLevel level = LogLevel.Information)`.

Единственный найденный внешний caller: `WorkerBridge/Services/TaskExecutor.cs`, `TaskExecutor.Execute(UIApplication application, TaskFile task, ExportRequest request)`. Он вызывает `ManageDocumentLinks` после audit/detach-открытия; `ExecuteExport(...)` передаёт предупреждения в `WorkerBridge/Services/ResultFileMapper.cs`, `ResultFileMapper.FromExport(ExportResult result, string revitFilePath, IReadOnlyList<string> linkWarnings)`. Эти файлы read-only.

`RevitBIMFusion/Commands/ExportCommandHandler.cs` и диагностический AUTODIM не вызывают экспортную очистку связей. Не добавлять им такой вызов.

Read-only код зависимостей: `RevitUtils/Helpers/TransactionHelper.cs`, `CommonUtils/FileSystem/DirectoryLocator.cs`. Правила API и Worker сверяйте с разрешёнными для актуализации `RevitUtils/AGENTS.md`, `Docs/BimPluginContract.md`. Существующие `GetSection`, `TryGetExternalFileReference`, `IsInvalidElementException`, `SafeLinkName`, `SafeLinkPath`, `DescribePath`, `Safe`, `CountLinks`, `LogKept` остаются Revit adapter.

GitNexus был запрошен первым: устаревший impact сообщил `CRITICAL` с посторонними AutoDIM-ссылками. Это не достоверный охват изменений и не разрешение считать риск низким. Обновите индекс, повторите impact и подтвердите usages исходниками; сообщите Владелцу фактический HIGH/CRITICAL до правки.

## Новые идентификаторы

Следующие типы **НОВЫЕ**. Разместите их в `RevitUtils/Helpers/LinkRules.cs`, namespace `RevitUtils.Helpers`. Все типы `internal`:

```csharp
internal enum LinkRemovalReason { DuplicateName, ReplacedByLoadedCopy, ExcludedSection, Unloaded, Invalid }
internal enum LinkReferenceState { NotRead, Invalid, Missing, Available }
internal readonly record struct LinkState(bool IsLoaded, LinkReferenceState ReferenceState, string SectionName);
internal readonly record struct LinkDeleteResult(bool Succeeded, string Name);
internal readonly record struct LinkRuleResult(string? KeepReason, string? Warning);
```

В новом `internal static class LinkRules` добавьте два входа:

```csharp
internal static IReadOnlyList<int> SelectKeepers(int count, Func<int, string?> readValidName, Func<int, bool> isLoaded, Func<int, LinkRemovalReason, bool> tryDelete);
internal static LinkRuleResult ApplyLinkRule(string activeSection, LinkState link, Func<LinkRemovalReason, string, LinkDeleteResult> tryDelete);
```

`int` здесь — индекс исходного списка Id, а не числовое значение `ElementId`. Callback синхронный; результат удаления означает фактический результат существующего `TryDeleteLink`. Вне вызова правила callback и Revit handles не сохраняются.

## Правила SelectKeepers

1. Обойдите индексы `0..count-1` в исходном порядке.
2. Вызовите `readValidName(index)` перед обработкой каждого индекса; `null` пропустите.
3. Храните keeper-индексы в `Dictionary<string,int>` с ёмкостью 10 и прежним обычным сравнением имён; регистр и пробелы значимы.
4. Первое имя добавьте без чтения loaded.
5. Для дубля прочитайте loaded текущего индекса, затем keeper.
6. Для loaded current/unloaded keeper вызовите удаление keeper с `ReplacedByLoadedCopy`; замените keeper только при `true`.
7. Для остальных сочетаний вызовите удаление current с `DuplicateName`; keeper не меняйте при любом результате.
8. Верните значения словаря без дополнительной сортировки.

При неудачной замене текущая loaded-копия остаётся в документе, но не становится keeper и не проходит дальнейшую обработку. Это существующее поведение. Не исправлять его в этом билете.

Не считывайте заранее все имена: удаление может сделать более поздний элемент недействительным. Не составляйте заранее список успешных удалений.

## Правила ApplyLinkRule

Сравнение `activeSection == "STR"` и `SectionName == "ELE"` точное, с учётом регистра, без Trim. Во всех ветках сохранения callback удаления не вызывается, Warning равен null. Во всех ветках удаления KeepReason равен null.

| Условие                                 | Решение / KeepReason                  | LinkRemovalReason и строка reason для удаления                          |
| --------------------------------------- | ------------------------------------- | ----------------------------------------------------------------------- |
| Не STR, loaded                          | сохранить: `loaded`                   | —                                                                       |
| Не STR, unloaded                        | удалить                               | `Unloaded`, `not loaded`                                                |
| STR, reference Invalid                  | удалить                               | `Invalid`, `invalid link, no file reference`                            |
| STR, reference Missing                  | сохранить: `no file reference object` | —                                                                       |
| STR, Available, ELE, loaded             | сохранить: `loaded, section ELE`      | —                                                                       |
| STR, Available, ELE, unloaded           | удалить                               | `Unloaded`, `not loaded, section ELE`                                   |
| STR, Available, другой раздел, loaded   | удалить                               | `ExcludedSection`, `loaded, section {sectionName} (STR keeps ELE only)` |
| STR, Available, другой раздел, unloaded | удалить                               | `ExcludedSection`, `not loaded, section {sectionName}`                  |

Вне STR `ReferenceState` и `SectionName` не влияют на решение. Для невозможного входа STR/NotRead выбросьте `InvalidOperationException` до callback; adapter не должен создавать такой вход.

После удаления верните точное предупреждение по `LinkDeleteResult`; не формируйте его в adapter:

| Причина         | Succeeded=true                            | Succeeded=false                                        |
| --------------- | ----------------------------------------- | ------------------------------------------------------ |
| Unloaded        | null                                      | null                                                   |
| Invalid         | `Удалена недействительная связь '{name}'` | `Недействительная связь '{name}' — удалить не удалось` |
| ExcludedSection | null                                      | null                                                   |

Dedupe, ExcludedSection и Unloaded не создают пользовательских предупреждений при любом исходе удаления. Unloaded остаётся штатной операцией; ошибки удаления остаются в существующем журнале. В `LinkDeleteResult` нет Path: путь нужен только существующему `TryDeleteLink` для журнала.

## Интеграция и порядок чтения

1. Сверьте базу, usages и модульные AGENTS; выполните актуальный impact до изменения C#.
2. Реализуйте оба входа `LinkRules` по правилам выше.
3. Сохраните сигнатуру `LinkHelper.DeduplicateLinksByName(...)` и единственный существующий collector в начале метода.
4. Вызовите `LinkRules.SelectKeepers` по существующему `allIds`; верните выбранные исходные `ElementId`, не преобразуя их в int/long.
5. В callback имени сохраните прежнюю проверку `doc.GetElement(...) is RevitLinkType`/`IsValidObject` и warning `(dedupe)`; при отказе верните null.
6. В callback loaded используйте существующий `RevitLinkType.IsLoaded(doc, allIds[index])`.
7. В callback удаления получите текущий `RevitLinkType`; при отсутствии верните false; используйте существующий `TryDeleteLink` с прежними причинами `duplicate name` либо `duplicate name, replaced by loaded copy`.
8. Добавьте `string activeSection` после `linkType` в двух private-методах; из non-STR handler удалите неиспользуемый warnings. Обновите два вызова в `ManageDocumentLinks`. Итоговые сигнатуры: `private static void HandleStrSectionLink(Document doc, RevitLinkType linkType, string activeSection, List<string> warnings, ILogger? logger)` и `private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, string activeSection, ILogger? logger)`.
9. В `HandleUnloadedLink` прочитайте только IsLoaded; создайте `LinkState` с `NotRead` и пустым разделом.
10. В `HandleStrSectionLink` сначала вызовите существующий `TryGetExternalFileReference`; false означает Invalid, true/null означает Missing. В этих двух случаях IsLoaded не читать.
11. Для ненулевого external reference сначала вызовите прежний `GetSection`, затем IsLoaded; используйте Available.
12. Из обоих методов вызовите `LinkRules.ApplyLinkRule`; непустой KeepReason передайте в существующий `LogKept`. Только STR handler добавляет ненулевой Warning в warnings; вне STR предупреждений правила не возвращают.
13. Добавьте в `LinkHelper` один **НОВЫЙ** private adapter `private static LinkDeleteResult DeleteLinkForRule(Document doc, RevitLinkType linkType, LinkRemovalReason removalReason, string reason, ILogger? logger)`.
14. В `DeleteLinkForRule` для Unloaded вызовите существующий `TryDeleteLink` с Information; верните фактический успех и пустое Name. Имя и путь для журнала уже читает `TryDeleteLink` до Delete; дополнительных чтений для удалённого warning не выполняйте.
15. Для Invalid сначала получите `SafeLinkName`, затем повторно проверьте `IsValidObject`; уже invalid даёт прежний warning журнала `Link NOT removed: {LinkName} | object already invalid` и false без Delete.
16. Для допустимого Invalid используйте существующий `TryDeleteLink` с `LogLevel.Warning`; верните фактический успех и заранее прочитанное Name.
17. Для ExcludedSection вызовите прежний `TryDeleteLink` с Information; Name результата оставьте пустым, дополнительных чтений для warning не выполняйте.
18. Сохраните `TryDeleteLink` без изменения, включая чтение диагностического имени/пути до Delete и false при исключении либо нуле удалённых Id.
19. Удалите private `RemoveInvalidLink` и `DeleteUnloadedLink` только после переноса поведения и проверки отсутствия оставшихся вызовов.
20. Подключите `RevitUtils/Helpers/LinkRules.cs` в существующий тестовый проект одной строкой Compile Include; создайте тесты ниже.
21. Дополните `Docs/Architecture.md`: правила в `LinkRules`, API/TX/logging в `LinkHelper`, синхронный feedback фактического удаления. Обновите `RevitUtils/AGENTS.md`, `Docs/BimPluginContract.md`, `[Unreleased]` в `CHANGELOG.md` под отсутствие Unloaded warning.
22. Выполните автоматические проверки, ручные сценарии и reviewer.

Для callbacks dedupe используйте локальные функции/лямбды в `DeduplicateLinksByName`; отдельные передающие классы/методы не создавать. Тела adapter могут читать Revit и журналировать, но не повторять классификацию ELE/STR или выбор keeper.

Сохраните единственную `CheckLinks`-транзакцию, CountLinks до/после, проверку валидности keeper перед обработкой и прежнее исключение при неуспешном старте. Не меняйте обработку исключений в `GetSection`, `IsLoaded`, `TryGetExternalFileReference`, `Safe*`, `TryDeleteLink`.

## Тесты

Новая строка в `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`:

```xml
<Compile Include="..\RevitUtils\Helpers\LinkRules.cs" Link="RevitUtils\LinkRules.cs" />
```

Используйте xUnit в новом `AutoDimensionModule.Tests/LinkRulesTests.cs`. Проверяйте те же два входа, которые вызывает production; callbacks возвращают заранее заданные исходы и записывают порядок вызовов. Revit mock, Autodesk reference, новый пакет и `InternalsVisibleTo` не нужны.

Обязательные случаи `SelectKeepers`:

| Вход / исход                                                                   | Ожидание                                                      |
| ------------------------------------------------------------------------------ | ------------------------------------------------------------- |
| count=0                                                                        | Пустой результат; callbacks не вызваны                        |
| Уникальные имена                                                               | loaded/delete не вызваны                                      |
| `A`, `a`, `A `                                                                 | Три keeper; нормализации нет                                  |
| readValidName вернул null                                                      | Индекс пропущен                                               |
| Дубль; keeper/current: false/false, true/true, true/false; оба исхода удаления | Удаление current с DuplicateName; keeper прежний              |
| keeper/current: false/true; удаление keeper успешно / неуспешно                | ReplacedByLoadedCopy; keeper current / прежний соответственно |
| A unloaded, B loaded, C loaded; удаления успешны                               | Удаляются A, затем C; keeper B                                |
| То же; A ради B не удалён, A ради C удалён                                     | keeper C; B не удаляется и не становится keeper               |
| То же; обе попытки удалить A неуспешны                                         | keeper A; B/C отсутствуют в результате                        |
| Delete делает следующий индекс invalid                                         | Поздний readValidName возвращает null, индекс пропущен        |

Для дублей фиксируйте порядок IsLoaded: current, затем keeper. Не закрепляйте новый порядок разных имён.

Обязательные случаи `ApplyLinkRule`: каждая строка матрицы решений; оба исхода удаления; точные reason, Warning, KeepReason и число callbacks. Дополнительно:

- `str` проходит обычную ветку; `ele` и `ELE ` считаются другими разделами.
- STR/Missing сохраняется при обоих значениях IsLoaded.
- STR/Invalid даёт точную success/failure-строку.
- Не STR/loaded сохраняется при Invalid и NotRead без удаления.
- STR/NotRead выбрасывает `InvalidOperationException` без удаления.
- Unloaded при обоих исходах возвращает null Warning и null KeepReason; callback вызывается ровно один раз с точным reason. Переданное Name не попадает в пользовательский результат.
- Составной тест передаёт результаты `SelectKeepers` в `ApplyLinkRule`: если обе замены A неуспешны, обрабатывается только A; B/C не фильтруются следующей фазой.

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

Изменения реализации ограничены восемью разрешёнными файлами. Существующие public-имена не переименовывать; файлы frozen zone не удалять. Не переносить правила в CommonUtils, не менять XML, fresh-skip, ResultFileMapper, тексты invalid-сообщений или прочие бизнес-правила; согласованное исключение — отсутствие Unloaded warning. Не добавлять новые зависимости, общее форматирование, фоновые потоки или collectors в циклах.

Код выполняется в прежнем API-контексте Revit. `Document`, `RevitLinkType`, callbacks с handles и `ElementId` не хранить дольше вызова; не использовать после закрытия документа. Debug/Release.R19/R23/R24/R25/R26 должны собираться; индексы новых правил не зависят от ширины ElementId. Новые единицы измерения и версия API не вводятся.

Идентификатор отсутствует, новый идентификатор уже существует, код отличается от описания или сборка падает после правильного diff — STOP. Основной агент записывает точное отличие/ошибку в `tasks/02-architecture-depth/progress.md`. Не угадывать и не расширять allowlist. Отсутствие контрольной модели/Revit — блокер ручной части, не PASS.

## DoD

- Production и тесты используют одни `LinkRules.SelectKeepers` и `LinkRules.ApplyLinkRule`.
- Выбор keeper целиком в LinkRules; замена зависит от реального успеха удаления.
- STR/ELE, классификация удаления и пользовательские warning целиком в LinkRules; adapter не дублирует эти решения.
- Нет предварительного чтения всех имён/references; прежний порядок чтения и исключений сохранён.
- Новый файл не использует Autodesk, IO, logging, async; все новые типы internal.
- Публичный вход, CheckLinks, TryDeleteLink, XML и Worker callers сохранены.
- Пройдены тестовые матрицы, все существующие тесты и десять сборок.
- Diff реализации ограничен восемью файлами; результат билета 01 сохранён. Отдельные изменения Markdown по очистке документации описаны в README; ручные результаты и блокеры фиксируются отдельно.

## Субагенты

Передайте полный текст этого билета и соответствующее задание. Только основной агент обновляет progress.

- **Explorer.** «Сверь fcd6332 и описание с `RevitUtils/Helpers/LinkHelper.cs`, `WorkerBridge/Services/TaskExecutor.cs`, `WorkerBridge/Services/ResultFileMapper.cs`, `CommonUtils/FileSystem/DirectoryLocator.cs`, `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`, `RevitUtils/AGENTS.md`, `Docs/BimPluginContract.md`. Подтверди usages, ленивое чтение, case-sensitive сравнения, warning и feedback Delete. Проверь отсутствие предложенных новых файлов/типов. Ничего не меняй. Верни MATCH/DRIFT, сигнатуры и максимум 15 строк».
- **Implementer.** «Реализуй включённый билет 02. Владение: `RevitUtils/Helpers/LinkHelper.cs`, новый `RevitUtils/Helpers/LinkRules.cs`, `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`, новый `AutoDimensionModule.Tests/LinkRulesTests.cs`, `Docs/Architecture.md`, `RevitUtils/AGENTS.md`, `Docs/BimPluginContract.md`, `CHANGELOG.md`. Ты работаешь не один: сохраняй чужие изменения, включая результат билета 01. Выполни проверки и STOP; верни сигнатуры, результаты команд и блокеры, без целых файлов».
- **Reviewer.** «Проверь diff в `RevitUtils/Helpers/LinkHelper.cs`, `RevitUtils/Helpers/LinkRules.cs`, `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`, `AutoDimensionModule.Tests/LinkRulesTests.cs`, `Docs/Architecture.md`, `RevitUtils/AGENTS.md`, `Docs/BimPluginContract.md`, `CHANGELOG.md` по DoD включённого билета 02. Проверь всю последовательность трёх дублей, failed Delete, invalid/null reference, чтение только нужных свойств и точные warning. Ничего не меняй. Верни PASS/FAIL, места и максимум 10 замечаний».

Вне объёма: восстановление связей, UNC-подстановка, исправление отказа удаления, предупреждение для intentional STR-фильтрации, изменение Ribbon/AUTODIM/RESAVE, сохранение исходного RVT. Запрет на добавление Unloaded warning входит в текущую адаптацию.

## Проверка в Revit

1. Получите контрольные копии ARC и STR с загруженными/незагруженными связями, включая ELE для STR. Реальные пути пока UNVERIFIED; подтвердите их у Владелца. Снимите baseline журнала/ResultFile и SHA256 RVT до изменения.
2. Закройте Revit, соберите/deploy host для установленной версии и перезапустите. Используйте обычный токен, доступные диски и отдельный процесс без открытых пользовательских документов.
3. Создайте новый TaskFile по `Docs/TaskFile.schema.xsd`: commandText DATA, абсолютные filePath копии и уникальный resultFilePath. Прежний DATA-результат должен отсутствовать только в выделенной тестовой папке, чтобы fresh-skip не обошёл LinkHelper.
4. Запустите дочерний `Revit.exe /language RUS` с `REVITBIMFUSION_TASK_FILE` только в его окружении. Ожидание: audit/detach, экспорт, завершение без сохранения RVT.
5. Для ARC сравните с baseline: loaded сохранена, удалённая unloaded не создаёт пользовательского warning; `Links [Section]: before -> after` и решения журнала совпадают.
6. Для STR сравните с baseline: loaded ELE сохранена, unloaded ELE и non-ELE удаляются без пользовательского warning. Ожидание: прежний результат экспорта; ResultFile отличается только отсутствием прежнего Unloaded warning. Предупреждения invalid сохраняются.
7. Сравните SHA256 входных RVT до/после: неизменны. Invalid-reference, failed Delete и три дубля проверяются unit callbacks; аварийный Revit API-вызов ради ручного теста не создавать.
8. Запишите результаты и недоступные ручные случаи в progress. На исходной открытой модели вызовите обычный Ribbon EXPORT: состав связей не должен измениться.
