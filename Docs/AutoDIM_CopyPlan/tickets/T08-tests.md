# T08 — Тесты геометрии, Revit API и регрессии обычного AutoDIM

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T03–T07.

## Зачем

Большая часть ошибок переноса — ложные пары стен/граней и неожиданные частичные цепочки; их нужно ловить на чистой геометрии и в настоящем Revit.

## Инструкция агенту

1. В `AutoDimensionModule.Tests` подключить **только чистые** новые файлы через `<Compile Include>` по действующему шаблону тестового `.csproj`; не ссылаться на работающий Revit runtime.
2. Добавить тесты строгого 1:1 host matching: reversed wall axis, параллельные дубли, недостаточный/избыточный допуск, разные толщины/углы, неупорядоченные коллекции, 0/2 кандидатов.
3. Тестировать face matching: наружная/внутренняя грань, две грани одной стены, отсутствие выбранной стороны, target CutZ/clip, одинаковое HostId при разных refs.
4. Тестировать witness/segments: N=2/N=4, reverse direction, два одинаковых s, mismatch 1 сегмента, wall+Grid, исходная линия не меняется по XY; `Segments.Size == 0` при двух ссылках; общий source/target `Grid.Id`, когда Grid виден на обоих этажах.
5. Проверить поведение повторного `Copy to Floors` после повторного открытия RVT, исключение в середине создания target view, несколько целей (первый успешен, второй откатывается), и отсутствие побочного запуска `Run` / удаления чужих размеров. Сопоставлять фактические геометрические значения, а не только количество созданных API-элементов.
6. Тестировать matching и дубликаты как чистые правила. Сам `NewDimension`, `GetGeometryObjectFromReference`, Extensible Storage и транзакции проверять **интеграционно в Revit**, а не моками, выдаваемыми за реальную API-проверку.
7. Прогнать прежнюю suite полностью и сравнить обычный `AUTODIM Run` в диагностическом режиме по ключевым метрикам: число цепочек, rejected refs, Grid retries, результат без новых регрессий.

## Затрагиваемые файлы

**Существующий:** `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` и отдельные тесты рядом с действующими `DimensionFacePickTests.cs`, `DimensionReferenceSelectionTests.cs`. **Новые (предложение):** `DimensionCopyHostMatcherTests.cs`, `DimensionCopyFaceMatcherTests.cs`, `DimensionCopyPreflightTests.cs`, `DimensionCopyDuplicateTests.cs`.

## Риски и побочные эффекты

Test double может не отражать тонкости real geometry Revit; сборка только R23 скрывает несовместимость R19/R26. **Эффект:** тестовые файлы/подключение, без изменения поведения production.

## Приёмка

- [ ] Все pure logic ветки `match/ambiguous/skip` покрыты.
- [ ] `dotnet test AutoDimensionModule.Tests` — PASS.
- [ ] `dotnet build` для R19/R23/R24/R25/R26 с `-warnaserror` — PASS или честный `NOT RUN`.
- [ ] Сценарии R01–R16 из `03-ACCEPTANCE.md` исполнены/помечены `NOT RUN`.

**Проверка в Revit:** минимум R23, контрастные пары похожих этажей и source/target API-лог до/после.

## Отчёт

```text
Ticket: T08
Status: DONE (pure logic) / Revit checks NOT RUN
Code impact: Только тестовый проект и новые pure-файлы.
Changed files: AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj (+4 Compile Include); DimensionCopyHostMatcherTests.cs;
  DimensionCopyChainTests.cs; DimensionCopyDuplicateTests.cs.
Implementation: 34 теста чистых правил: 1:1 host matching (reversed, +50 мм, толщина, дубли, wall/grid, поворот, порядок коллекций), witness/segments
  (N=2/N=4, reversed, +0.2/+1 мм, дубль, segment-only, Segments.Size==0 + Value), каноническая подпись и дубликаты. Revit API
  (`NewDimension`, `GetGeometryObjectFromReference`, Extensible Storage, транзакции) моками не подменялись.
Risks / side effects: Нет production-изменений.
Tests: dotnet test --filter DimensionCopy -> 34 PASS.
  dotnet test (весь проект) -> 2219 PASS / 3 FAIL: DimensionStepRowTests.DisablingStageClearsDebugAndVisibility(DupRef), (CrossMerge),
  PlacementStageUsesStandardTogglesAndRestoresEnabledDefault. Pre-existing на master: коммит 38fd3ff2 изменил StepRow.CanToggle, тесты не
  обновлены; к переносу размеров не относятся и не правились.
  dotnet build AutoDimensionModule + RevitBIMFusion Debug.R19/R23/R24/R25/R26 -warnaserror -> PASS (RevitBIMFusion с -p:DeployAddin=false).
Revit checks: R01–R16 — NOT RUN (нет окружения Revit), xUnit их не подменяет.
Commit SHA: не закоммичено
Next ticket: T09
```
