# Проверка автоматического AUTODIM, 2026-10-23

Контракт: [AUTODIM](../BimPluginContract.md#autodim), навык: [run-autodim](../../.agents/skills/run-autodim/SKILL.md).

## Проверки

- 1851 xUnit-тест прошёл, без failures/skips. Новые проверки: options AUTODIM, совместимость export parser, ribbon success против worker complete, отказ создания/visibility commit, входной XML Analysis.
- Host Debug.R19/R23/R24/R25/R26 с SDK 10 и -warnaserror: 0 предупреждений/ошибок. Требования IDE0011 исправлены, затем все пять целей собраны повторно.
- Подставной процесс в scripts/test-run-autodim.ps1: done→0, failed→1, нет ResultFile→3, повреждённый XSD→3, timeout→124, занятая папка→2. Проверены Unicode/пробелы/&, неизменность env родителя, сохранение занятой папки и чужого одноимённого процесса, завершение собственного процесса.

## Реальный Revit 2023

Два полных прогона рабочей копии TEST_AR1_M3.rvt с SHA256 CD56A880A7237BDE36B800CDFFCD80DF19D9F5FB6B2155522699B3C31A41119F:

- Analysis=false и Analysis=true; оба обработали 3 подходящих вида, пропустили 43 шаблона, pending/running 0.
- Виды 3506938/5913356/5913366: Partial, неразмещённые подписи 11/27/22; общий ResultFile failed и exit 1 соответствуют строгому контракту.
- Каждый лог подтверждает rollback группы. Проверявшийся RVT не изменился; исходный пользовательский RVT не передавался этим процессам. Save/SaveAs не вызывается.
- В обоих случаях сохранены summary, settings snapshot, opening log и 3 view logs. Analysis=true создал ещё 3 отдельные analysis.md: 15913/24311/21967 байт.
- Общий XML после теста восстановлен побайтно: SHA256 40973A14BDF9ACBB880C831A5E2CB052A9B1A5CD66F71FE4946EA42BCF4D4F72.
- Распознаваемый диалог отсутствующей связи обрабатывался существующим монитором add-in; управления UI агентом не было.
- Один ошибочно подготовленный промежуточный тест был остановлен только по собственному PID; runner сохранил диагностику и вернул 3. Затем выполнен полный правильный прогон.

Локальные артефакты: Documents/RevitBIMFusion/Runs/AUTODIM/validation-20261023-first и validation-20261023-analysis-confirmed. Время этих запусков не является benchmark алгоритма.

## Standards

Три замечания исправлены: using ModelPath/UIDocument, ToElement<ViewPlan>, точный artifacts/opening.log в навыке. Повторный просмотр — остаточных замечаний нет.

## Spec

P2 исправлен: отказ DIM visibility TX участвует в DimensionResult.IsComplete; ribbon IsSuccess сохранён. Фабрика проверена тремя комбинациями создания/commit, плюс прежним Partial-сценарием. Повторный просмотр — замечаний нет.

## Ограничения

Реальные прогоны — одна модель, Revit 2023; другие версии проверены сборкой. Отдельный primary/dependent сценарий, реальный отказ visibility TX и неизвестные диалоги других моделей не воспроизводились. Возможность вложенных групп подтверждена [исследованием](https://github.com/Yerkebulan777/RevitBIMFusion/blob/6e4bad110aeec793f19bad10d32a8d49a5b94af5/Docs/Research/2026-10-23-autodim-worker-isolation.md); фактический rollback проверен на трёх видах. Это не полная приёмка качества этапа 13.

Предкоммитный граф после принудительного обновления: 32 файла, 84 изменённых symbols, 75 execution flows; risk critical из-за общих входов Worker/AutoDIM/settings. MCP detect_changes(all) вернул полный список 84/75, без partial/truncated; CLI подтвердил тот же объём. Это анализ влияния, не доказательство отсутствия багов; затронутые входы проверены tests/build/review и Revit-прогонами выше.
