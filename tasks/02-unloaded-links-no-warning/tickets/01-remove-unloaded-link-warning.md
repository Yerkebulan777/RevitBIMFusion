# 01 — Убрать предупреждение об удалении незагруженной связи

- ID: 01.
- Статус: историческая спецификация требования; отдельно не исполняется. Реализация включена в [адаптированный архитектурный билет 02](../../02-architecture-depth/tickets/02-link-selection-rules.md); результаты — в progress.md.
- Зависит от: нет.
- Приоритет: Critical.
- Риск: low — инженерная оценка минимального изменения; актуальный GitNexus impact ещё требуется.
- Репозиторий: `Yerkebulan777/RevitBIMFusion`, ветка `master`, база `fcd6332d517791ef457828acbbc0e9fe8bc20d51`.

## Контекст и область изменения

Владелец считает удаление незагруженной связи нормальным. Сейчас `DeleteUnloadedLink` после успешного `TryDeleteLink` добавляет `Удалена незагруженная связь '…' (…)` в список предупреждений. Этот список попадает в XML-результат Worker. Уберите источник сообщения, сохранив удаление и журнал.

Разрешённые файлы:

| Путь                               | Изменение                                                   | Риск и побочный эффект                                            |
| ---------------------------------- | ----------------------------------------------------------- | ----------------------------------------------------------------- |
| `RevitUtils/Helpers/LinkHelper.cs` | Прямые вызовы `TryDeleteLink` вместо обёртки предупреждения | Проверить обычную ветку и `STR`/`ELE`; удаление остаётся прежним  |
| `Docs/BimPluginContract.md`        | Уточнить `warningMessage` и абзац запуска Revit             | Контракт больше не обещает предупреждение для незагруженной связи |
| `RevitUtils/AGENTS.md`             | Уточнить правило `LinkHelper.ManageDocumentLinks`           | Будущие агенты сохраняют согласованное поведение                  |

Все методы ниже находятся в `RevitUtils.Helpers.LinkHelper`, файл `RevitUtils/Helpers/LinkHelper.cs`:

- `public static IReadOnlyList<string> ManageDocumentLinks(Document doc, string activeSection, ILogger? logger = null)` вызывает `HandleStrSectionLink` при `activeSection == "STR"`, иначе `HandleUnloadedLink`.
- `private static void HandleStrSectionLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)` вызывает `DeleteUnloadedLink` только для незагруженной связи раздела `ELE`; остальные разделы уже удаляются через `TryDeleteLink`.
- `private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)` вызывает `DeleteUnloadedLink`, когда `RevitLinkType.IsLoaded(doc, linkType.Id)` возвращает false.
- `private static void DeleteUnloadedLink(Document doc, RevitLinkType linkType, string reason, List<string> warnings, ILogger? logger)` имеет два указанных вызова в этом классе.
- `private static bool TryDeleteLink(Document doc, RevitLinkType linkType, string reason, ILogger? logger, LogLevel level = LogLevel.Information)` выполняет `doc.Delete`, пишет успешное удаление на переданном уровне, ошибки — через `LogError`/`LogWarning`.
- `private static void RemoveInvalidLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)` сохраняет предупреждения о недействительных связях.

Проверенные потребители, только для чтения:

- `WorkerBridge/Services/TaskExecutor.cs`: `WorkerBridge.Services.TaskExecutor.Execute(UIApplication application, TaskFile task, ExportRequest request)` передаёт список из `ManageDocumentLinks` в `ExecuteExport`.
- `WorkerBridge/Services/ResultFileMapper.cs`: `WorkerBridge.Services.ResultFileMapper.FromExport(ExportResult result, string revitFilePath, IReadOnlyList<string> linkWarnings)` при успехе передаёт список в `FormatLinkWarning`; пустой список даёт null.
- `WorkerBridge/Core/Contracts.cs`: `WorkerBridge.Core.ResultFile.Done(string outputFiles, string? warningMessage = null)` сохраняет `WarningMessage`.
- `WorkerBridge/Core/XmlIo.cs`: `WorkerBridge.Core.ResultFileWriter` не записывает элемент `warningMessage` для null.

`UNVERIFIED`: полный внешний список вызовов. Устаревший GitNexus context вернул несвязанные ссылки; не считайте его доказательством отсутствия зависимостей. Explorer обязан проверить актуальный граф и поиск по именам до редактирования.

## Действия

1. Прочитайте корневой `AGENTS.md`, `RevitUtils/AGENTS.md` и `STYLEGUIDE.md` checkout репозитория.
2. Сверьте перечисленные сигнатуры и условия с базой и текущим HEAD.
3. Обновите GitNexus индекс своего checkout.
4. Выполните upstream `impact` для `DeleteUnloadedLink`, `HandleUnloadedLink`, `HandleStrSectionLink`, `ManageDocumentLinks` с явным путём репозитория.
5. Проверьте имена этих методов и квалифицированные вызовы `LinkHelper.ManageDocumentLinks` поиском по всем C#-файлам; сообщите пути и сигнатуры.
6. В `HandleStrSectionLink` замените вызов `DeleteUnloadedLink` на `_ = TryDeleteLink(doc, linkType, $"not loaded, section {sectionName}", logger);`.
7. В `HandleUnloadedLink` замените вызов `DeleteUnloadedLink` на `_ = TryDeleteLink(doc, linkType, "not loaded", logger);`.
8. Удалите параметр `List<string> warnings` из приватной сигнатуры `HandleUnloadedLink` и аргумент `warnings` из его вызова в `ManageDocumentLinks`.
9. Удалите приватный метод `DeleteUnloadedLink` вместе с комментарием, требующим предупреждения в результате.
10. В `Docs/BimPluginContract.md` задайте описание `warningMessage`: «Предупреждение при статусе `done` (например, удалены недействительные связи). Удаление незагруженных связей отражается только в журнале».
11. В абзаце запуска Revit файла `Docs/BimPluginContract.md` замените «(каждая удалённая связь — в `warningMessage`)» на «(удаление незагруженных связей отражается только в журнале)».
12. В `RevitUtils/AGENTS.md` замените правило «что не загрузилось — удаляется + warning с путём» на «что не загрузилось — удаляется, успешное удаление пишется в журнал на уровне Information без warningMessage».
13. Запустите проверки ниже из корня checkout.
14. Передайте diff рецензенту.

## Ограничения и STOP

Меняйте только три разрешённых файла. Не переименовывайте существующие символы. Разрешено только указанное удаление приватной обёртки и её неиспользуемого параметра. Сохраните `HandleStrSectionLink.warnings`, `RemoveInvalidLink`, `TryDeleteLink`, дедупликацию, фильтр `STR`, публичную сигнатуру `ManageDocumentLinks` и обработку ошибок. Не добавляйте зависимости, фильтрацию текста в WorkerBridge или несвязанное форматирование.

Сохраните `Transaction` с именем `CheckLinks` в текущем Revit API-контексте. Не вызывайте метод из пользовательской открытой модели, фонового потока или после закрытия документа. Не добавляйте collectors, `ExternalEvent`, транзакции или версионные API: используются прежние вызовы для Revit 2019/2023/2024/2025/2026.

STOP: отсутствует идентификатор; логика не соответствует описанию; обнаружен дополнительный вызов удаляемого метода; граф остаётся противоречивым/UNKNOWN; корректный diff не собирается. Основной агент записывает причину и результаты в `tasks/02-unloaded-links-no-warning/progress.md`. Не угадывайте реализацию и не расширяйте область изменения. Нет SDK или Revit — блокер проверки, не PASS.

## Автоматические проверки и DoD

SDK — из `global.json` (на базе `10.0.102`, `rollForward: latestFeature`). Из корня checkout, PowerShell:

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
foreach ($flavor in @('Debug','Release')) {
    foreach ($target in @('R19','R23','R24','R25','R26')) {
        dotnet build -c "$flavor.$target" -warnaserror
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $flavor.$target" }
    }
}
```

- Все 10 сборок и существующие тесты проходят; конфигурации и тестовый проект не меняются.
- Поиск `DeleteUnloadedLink` и `Удалена незагруженная связь` в `RevitUtils/Helpers/LinkHelper.cs` возвращает ноль совпадений.
- `HandleUnloadedLink` имеет сигнатуру `private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, ILogger? logger)` и один вызов с тремя аргументами в `ManageDocumentLinks`.
- Оба прямых вызова `TryDeleteLink` из шагов 6–7 присутствуют; журнал успешного удаления остаётся `Information`.
- Diff не меняет `RemoveInvalidLink`, `TryDeleteLink`, `ResultFileMapper`, XML-схемы или код оркестратора.
- Документация больше не обещает `warningMessage` для удаления незагруженной связи.
- Ручные проверки ниже и в `tasks/02-unloaded-links-no-warning/verification.md` выполнены; отсутствие прогона обозначено «не выполнено».

Новых ветвлений и самостоятельной логики нет; новый тест с имитацией Revit API не требуется. Существующие тесты не доказывают поведение `LinkHelper`: его проверяют ручные прогоны.

## Субагенты

Передайте каждому агенту полный текст этого тикета. Запросы ниже не требуют контекста основного агента.

**Explorer.** Ты проверяешь соответствие спецификации коду `Yerkebulan777/RevitBIMFusion`, база `master@fcd6332d517791ef457828acbbc0e9fe8bc20d51`. Читай `RevitUtils/Helpers/LinkHelper.cs`, `RevitUtils/AGENTS.md`, `Docs/BimPluginContract.md`, `WorkerBridge/Services/TaskExecutor.cs`, `WorkerBridge/Services/ResultFileMapper.cs`, `WorkerBridge/Core/Contracts.cs`, `WorkerBridge/Core/XmlIo.cs`. Подтверди сигнатуры и оба вызова `DeleteUnloadedLink`. Обнови индекс своего checkout, проверь upstream impact четырёх методов из шага 4 и вызовы текстовым поиском. Код не меняй. Верни MATCH или STOP, точные пути/сигнатуры, базу индекса, вызывающие методы, риск и оставшиеся UNVERIFIED; максимум 15 строк.

**Implementer.** Реализуй приложенный тикет в `Yerkebulan777/RevitBIMFusion` после MATCH explorer. Ты работаешь не один: сохраняй чужие изменения. Твоя область — только `RevitUtils/Helpers/LinkHelper.cs`, `Docs/BimPluginContract.md`, `RevitUtils/AGENTS.md`. Замени два вызова обёртки прямыми `TryDeleteLink`, удали обёртку и аргумент warnings только у `HandleUnloadedLink`, обнови два документа по шагам. Сохрани ошибки и предупреждения недействительных связей. Собери все 10 конфигураций и запусти существующие тесты командами тикета. Не меняй файлы пакета. Верни пути diff, итоговую приватную сигнатуру, результаты команд и блокеры; максимум 12 строк.

**Reviewer.** Проверь приложенный тикет и diff `RevitUtils/Helpers/LinkHelper.cs`, `Docs/BimPluginContract.md`, `RevitUtils/AGENTS.md` в `Yerkebulan777/RevitBIMFusion`. Сверь DoD: оба пути удаления без warningMessage, `TryDeleteLink`/`RemoveInvalidLink` без изменений, три разрешённых файла, актуальная документация, доказательства 10 сборок и тестов. Код не меняй. Верни PASS или FAIL с точными путями/сигнатурами и причинами; не выдавай непройденный Revit-прогон за PASS. Максимум 10 строк.

## Вне области

Изменение загрузки или удаления связей, suppression остальных предупреждений, изменение оркестратора/Telegram, повторный экспорт DWG, работа с путями сетевых дисков, перестройка логирования и создание Revit API-заглушек.

## Проверка в Revit

1. Разверните собранный хост в тестовый Revit 2023 и перезапустите его. Ожидается загрузка актуального add-in.
2. На копии модели раздела `ARC` сохраните одну обычную выгруженную RVT-связь; выполните Worker `DATA` при отсутствии готового DATA-результата. Ожидается фактическое открытие RVT и `Link removed` с причиной `not loaded` в журнале.
3. Откройте XML результата. Ожидается `status=done`; при отсутствии других предупреждений элемент `warningMessage` отсутствует.
4. Повторите на копии раздела `STR` с выгруженной связью `ELE`. Ожидается то же отсутствие предупреждения; в журнале причина `not loaded, section ELE`.
5. Повторите с загруженной связью `ELE` в `STR`. Ожидается `Link kept`, связь не удаляется.

Точные пути тестовых моделей, TaskFile и запуск процесса приведены в `tasks/02-unloaded-links-no-warning/verification.md`. Публичный `ManageDocumentLinks` вручную в открытой модели пользователя не вызывайте.
