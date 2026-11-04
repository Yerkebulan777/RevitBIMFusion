# Ход выполнения

База: `master@fcd6332d517791ef457828acbbc0e9fe8bc20d51`.
Статус пакета: код реализован; автоматические проверки пройдены; ручная приёмка Revit заблокирована настройкой H/V.

Только основной агент исполнителя обновляет этот файл. Не меняйте исходные требования билетов.

## Билеты

| ID  | Статус                     | Коммит реализации | Тесты                                  | 10 сборок  | Reviewer     | Revit                |
| --- | -------------------------- | ----------------- | -------------------------------------- | ---------- | ------------ | -------------------- |
| 01  | STOP: только Revit-приёмка | текущая ветка     | LabelApply 31/31; связанные 63/63 PASS | 10/10 PASS | PASS по коду | H/V не заданы        |
| 02  | STOP: только Revit-приёмка | текущая ветка     | LinkRules 41/41; соседние 35/35 PASS   | 10/10 PASS | PASS по коду | нет ARC/STR fixtures |

Допустимые статусы: `pending`, `running`, `PASS`, `STOP`. `PASS` билета требует всех его критериев; недоступная ручная проверка остаётся блокером, а не успешным результатом.

## Предварительные проверки

- Совпадение затронутых исходников с базой: не проверено исполнителем.
- Актуальность индекса GitNexus: не проверена исполнителем.
- Контрольный RVT, его путь и покрытие сценариев: `UNVERIFIED`.
- Результаты до изменения на контрольной модели: не получены.
- Готовность SDK, reference assemblies и версий Revit: не проверена исполнителем.

## Сквозная проверка

- `verification.md`: не выполнялась.
- Сохранность исходных RVT: не проверялась запуском.
- Сопоставление исходных и новых предупреждений/диагностики: не выполнялось.

## Журнал исполнителя

Для каждого запуска добавляйте дату, ID билета, команду, код возврата, краткий результат и путь к журналу. Для reviewer укажите PASS/FAIL и число исправляющих циклов. Для ручной проверки укажите версию Revit, модель и наблюдаемый результат каждого сценария.

При STOP запишите точный файл и символ, фактическое отличие или ошибку, последнюю успешную проверку и необходимое действие Владелца. Не заменяйте STOP догадкой или изменением объёма задачи.

### 2026-11-04 — начало реализации

- Ветка реализации: pr/architecture-depth.
- Рабочая копия: C:/Users/y.zhumabayev/.codex/worktrees/architecture-depth/RevitBIMFusion.
- Стартовый HEAD: 17c8cf06b51374adc0b5c4559da20abb70928208; исходники билетов совпали с fcd6332.
- Владелец явно вызвал implement: разрешена реализация C#, тестов и коммит в текущую ветку; зеркало sources не изменяется.
- Подготовлен SDK 10.0.403, npm ci; baseline dotnet test с фильтром LabelApplyTests: 14 PASS.
- GitNexus обновлён для этой рабочей копии на стартовом HEAD. Для MeasureAppliedLayout и ReadAppliedLabels риск HIGH сообщён Владелцу; ReadAppliedPosition — LOW. Граф процессов сообщает ограничение полноты обхода; конкретные callers дополнительно подтверждены исходниками.
- Решение Владелца: для билета 02 убрать пользовательские предупреждения об удалённой незагруженной связи, как требует tasks/02-unloaded-links-no-warning/. Предупреждения о недействительных связях и журналы сохраняются. Это заменяет строки Unloaded success в исходном билете и verification.
- Новое требование Владелца: проверить всю документацию, обновить полезное, удалить устаревшее и дубли. Удаление актуальной полезной документации не запрошено.
- Решение по проверкам: согласно явно вызванному implement, отдельные тестовые классы запускаются в процессе TDD; полный test suite — один раз в конце. Сборки всех конфигураций остаются обязательными.

### 2026-11-04 — билет 01 и начало билета 02

- Билет 01: RED — новый тест не собирался (CS0117: MeasureAppliedLayout отсутствовал); GREEN — LabelApplyTests 31/31.
- Связанные LabelForecastTests, LabelGeometryTests, PlanCompletionTests, PlanVerificationTests: 63/63 PASS.
- Все десять конфигураций Debug/Release.R19/R23/R24/R25/R26: exit 0. Запуски без LaunchRevit, DeployAddin, DeployRevitAddin, BuildMsi. Журналы: artifacts/validation/architecture-depth/ticket01-<Configuration>.log.
- Reviewer билета 01: PASS по коду, блокирующих замечаний нет. Ручной Revit ещё не выполнен; общий PASS билета не объявлен.
- Explorer билета 02: исходники MATCH; адаптация поведения предупреждений явно согласована Владелцем. LinkDeleteResult имеет только Succeeded/Name; Path не нужен. Non-STR handler не принимает warnings.
- Актуальный upstream impact всех изменяемых методов LinkHelper: HIGH, сообщён Владелцу до изменения. Реальный Delete, порядок чтения и CheckLinks сохраняются.
- Контрольная модель предоставлена: C:/Users/y.zhumabayev/Yandex.Disk/TEST_AR1_M3.rvt, 93 294 592 байта. Revit 2023 установлен и на момент подготовки закрыт.
- scripts/test-run-autodim.ps1: exit 1; самотест не прошёл preflight из-за отсутствия Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml (runner exit 2). Это блокер окружения, исходники runner не менялись.
- Запрошены существующий XML или реальные имена HorizontalType/VerticalType. Запуск Revit без достоверных настроек не выполнялся.
- Отдельные воспроизводимые ARC/STR fixtures для экспортного Worker пока не предоставлены.

### 2026-11-04 — итог кода, настроек и документации

- Билет 02: 14 RED → 14 PASS; затем 27 RED + 14 PASS → 41 PASS. Соседние классы OutputFreshness/TaskFile/SheetExport: 35 PASS. Reviewer: PASS по коду.
- Дополнение Владелца: XML настроек хранится рядом с AutoDimensionModule.dll. Изменены FilePath, runner, его self-check, CleanBeforeDeploy и условие RemoveFolderEx в Installer/Package.wxs.
- Новый тест пути XML сначала RED, затем DimensionAlgorithmSettingsTests 55/55 PASS. Реальный MSBuild-fixture сначала удалял XML (RED), после исправления сохраняет XML и expected DLL, удаляет stale.dll (GREEN).
- scripts/test-run-autodim.ps1: итоговый PASS, собственные XML/модель/фальшивый worker; done/failed/missing/invalid/timeout, occupied output, cache, сохранение sentinel и окружения.
- Полный набор тестов: 2602/2602 PASS, 0 skipped; журнал artifacts/validation/architecture-depth/final-tests.log.
- Финальные Debug/Release.R19/R23/R24/R25/R26: 10/10 exit 0; Installer Release.R23 собран без установки, 0 warnings/errors.
- Ревью Spec: PASS по коду. Standards нашёл три P3: однострочная сигнатура, порядок нового private-метода, многооператорные callbacks. Они исправлены; повторные LabelApply 31/31 и связанные 63/63 PASS. Финальная перепроверка Standards выполняется отдельно.
- Документация: инвентаризированы 75 Markdown; удалены 9 подтверждённо устаревших файлов; оставшиеся 66 проверены по 395 локальным ссылкам/якорям без ошибок. ADR, нерешённые предложения и исторические измерения сохранены.
- Computer Use дважды вернул: Computer Use was not approved to use revit. UI-действия в Revit не выполнены; отказ не обходился другими средствами UI.
- Плагин Debug.R23 развёрнут. Отсутствующий XML создан через штатные CreateDefault/TrySave рядом с DLL: %APPDATA%/Autodesk/Revit/Addins/2023/RevitBIMFusion/AutoDimensionAlgorithm.xml. Существующий файл перед созданием отсутствовал; значения по умолчанию, имена H/V не угадывались.
- Реальный runner на TEST_AR1_M3.rvt: preflight exit 2, Set HorizontalType and VerticalType in AutoDimensionAlgorithm.xml before running AUTODIM. Revit не запущен, фактический Apply/rollback на модели не проверен.
- SHA256 исходного RVT до/после совпал: 766DCB7DA1DD081AC348415D563EAF888F0D83C5CD0030F5995FB388DDEECF83.
- Ручные критерии verification.md остаются NOT RUN/blocked, общий PASS пакета не объявляется. Нужны реальные H/V и отдельные ARC/STR fixtures; MSI upgrade/uninstall реально не выполнялись.

### 2026-11-04 — окончательное расположение XML

- Последнее решение Владелца заменило каталог DLL на C:/Users/y.zhumabayev/Documents/RevitBIMFusion/Settings.
- Фактический AutoDimensionAlgorithm.xml перенесён без перезаписи файлов. До/после: 185 байт, SHA256 449E829282DFFC657997227D279B2DB406FAA8627FD373D39AB5CA7161922D8F.
- FilePath и runner используют MyDocuments/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml; прежних fallback и дополнительных параметров пути нет.
- Исключения для XML в Directory.Build.targets и Installer/Package.wxs удалены из diff: настройки теперь вне каталога плагина. Обе исходные конфигурации совпадают с базой; прежняя запись о специальном условии MSI описывает отменённый промежуточный вариант.
- Тест нового пути: RED, затем DimensionAlgorithmSettingsTests 55/55 PASS.
- Самотест runner использует временный XML по фиксированному пути с атомарным backup и восстановлением. При совпавшей hash восстанавливается оригинал, при конкурентных изменениях сохраняются все версии; восстановления нельзя лишить ошибкой cache/sentinel cleanup.
- Найденные два P1 самотеста исправлены до запуска с реальными настройками. Регрессионная проверка actual finally на TEMP fixtures: 9/9 PASS; исходный XML не использовался в этих сценариях.
- Обычный самотест fake-worker: exit 0; пользовательский XML восстановлен побайтно, остаточных runner-backup/runner-fixture файлов нет.
- Финальное ревью последнего пути и восстановления XML: Spec PASS, новых дефектов нет. Предыдущие Standards замечания исправлены и перепроверены: PASS.
- Полная итоговая проверка текущего пути, десять сборок и последнее развёртывание фиксируются ниже после завершения.
- H/V по-прежнему не заданы; реальные AUTODIM и ARC/STR-сценарии не выполнены. Перемещение XML не означает прохождение Revit-приёмки.

### 2026-11-04 — проверки окончательного варианта

- Полный suite после последнего изменения пути: 2602/2602 PASS, 0 skipped (settings-path-final-tests.log).
- Все десять Debug/Release.R19/R23/R24/R25/R26: exit 0 (settings-path-<Configuration>.log).
- scripts/test-run-autodim.ps1: exit 0; SHA256 реального XML до/после неизменен: 449E829282DFFC657997227D279B2DB406FAA8627FD373D39AB5CA7161922D8F.
- Последняя сборка хоста Debug.R23 развёрнута, Revit не запускался. Текущий плагин и runner используют каталог Settings в Documents.
- Итоговый MSI Release.R23 собран без установки: 0 warnings, 0 errors (settings-path-installer-R23.log).
- Все журналы: artifacts/validation/architecture-depth/. Регрессионный proof восстановления XML сохранён там как settings-cleanup-regression.ps1; его inputs только TEMP.
- Последнее Spec-ревью четырёх файлов пути/самотеста: PASS. Standards-исправления ранее перепроверены: PASS.
- Код готов к коммиту; ручная Revit-приёмка остаётся заблокирована выбором реальных H/V и отсутствием ARC/STR fixtures. Никаких данных о реальном успешном Apply/rollback или MSI-upgrade не заявляется.
