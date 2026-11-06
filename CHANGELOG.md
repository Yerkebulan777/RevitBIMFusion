# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed

- AutoDIM склейка 11: `Area`, `Density`, `TextMargin` и `Crowding` не считаются и не входят в счёт при склейке (упаковка текста и теснота не запускаются). Порог линии `MergeLineMinScore` проверяет `gap own ctr prop len` (максимум 5), по умолчанию 3; диапазон настройки 0–5. До и после этапа 11 счёт полный: итоговые линии пересчитываются целиком. `LineScoreVersion="9"`: сохранённый порог линии заменяется умолчанием один раз. Число склеек может измениться в обе стороны — сравните прогон с прежним журналом.

- Имена логов RevitBIMFusion содержат PID экземпляра Revit; при слишком длинном пути Documents лог записывается в `%TEMP%/RevitBIMFusion/`.

- AutoDIM: плагин и runner читают общий пользовательский `Documents/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml`, вне каталога установки DLL. Перед первым запуском нужны H/V, сохранённые через Settings; runner XML не создаёт.

- Worker: штатное удаление незагруженной связи больше не добавляет `warningMessage`; удаление, STR/ELE-фильтрация и журнал сохраняются. Предупреждения о недействительных связях не изменены. Выбор keeper и результат обработки проверяются через внутренний `LinkRules` с фактическим результатом удаления.
- AutoDIM: подтверждение записанного текста и расчёт U/C/Unread выполняются через общий проверяемый `LabelApply.MeasureAppliedLayout`; чтение Revit, транзакции и порядок обработки сохранены.

- Worker-экспорт больше не копирует RVT в `%TEMP%\RBF-{GUID}` и не пишет `temporaryDirectoryPath`; модель открывается с отсоединением и закрывается без сохранения. Связи грузит сам Revit при открытии, как в обычной работе; add-in их не перезагружает, незагруженные удаляются. DATA-экспорт берёт имя модели из задачи, а не из `Document.PathName`.

- AutoDIM размещение 14: сдвиги размерных линий только по нормали с фиксированным шагом 250 мм, до 1000 мм от исходного положения. Полшага и отдельные положения по текстовым рядам удалены. `PlanAxisRows` теперь задаёт число шагов 250 мм (по умолчанию 3); предел 1000 мм ограничивает перебор четырьмя шагами. Заключительная склейка соблюдает направление и шаг для каждого исходного родителя.

- AutoDIM `Proportion`: балл теперь плавный колокол по ln(глубина впереди / глубина позади) относительно направления сдвига; пик 1 при φ:1 (впереди в 1,618 раза больше места), значение 0,5 при 1:1 и φ²:1. Обратное золотое сечение даёт 0,0625; любые промежуточные значения (0,15; 0,3; 0,7 …) вместо линейного спада до нуля на 1:4,24.
- AutoDIM склейка 11: два порога по умолчанию 3 — `MergePairMinScore` (`DimPairScore`) и `MergeLineMinScore` (`DimLineScore` без k; TextMargin и crowd считаются как остальные коэффициенты). Порог результата `MergeResultMinScore` (`merge-score`) удалён. Алгоритм: кандидаты проходят порог пары, затем порог линии; из прошедших выбирается склейка с большей суммой `DimLineScore` и `DimPairScore`; полная ничья (в пределах `DimLineScoreTieShare`) склейку не отменяет: решает нормаль сдвига, затем первая по позиции. Диапазон порога линии 0–8 (ноль отключает порог). Схемы `PairScoreVersion="5"`, `LineScoreVersion="8"` (6 пропущена): сохранённые прежние пороги заменяются умолчаниями один раз.
- AutoDIM склейка 11: `WallBetween` теперь линейный, `clamp(1 − 2·закрыто/длина, −1, 1)`: считаются только параллельные стены строго между осями, перекрывающие более короткую из двух линий; 0 — закрыта половина, −1 — целиком, +1 — стен нет. Настройка `WallBetweenMaxMm` («Стена между: перекрытие вдоль») удалена; сохранённое значение игнорируется. При равных длинах линий берётся худшая оценка из двух, порядок линий значения не меняет. В журнале отказа пары видны id стен и закрытая длина, в отказах `line-score`/`merge-score` дописаны факторы пары (`WallBetween`, `Unique`); `Unique` в списке факторов пары стоит сразу после `Common`. `PairScoreVersion="4"`: сохранённый `MergePairMinScore` из прежней схемы сбрасывается к значению по умолчанию.
- AutoDIM **Copy to Floors**: допуски позиции и длины сегмента 300 мм (грань цели, хосты, тождество цепочки). Привязка к не-стене (колонна, семейство) заменяется ближайшей гранью стены в радиусе 300 мм (значение копии может отличаться от источника, в логе предупреждение). Ссылка на ось стены без плоской грани (`geometry null`) берётся с оси стены и ставится на ближайшую грань цели. Размер на той же линии (поперёк ±300 мм, концы вдоль ±1000 мм) считается «уже есть». Сбой одной цепочки пропускает только её, остальные создаются. [Перенос](Docs/AutoDimension.md#перенос-размеров-на-этажи-copy-to-floors).
- PDF: формат бумаги снова применяется через временный `PrintSetting` `RBF …` (после перехода на один `InSession` листы печатались со свободными краями бумаги); после экспорта настройки удаляются из модели.
- Экспорт PDF по кнопке печатает только через стандартный `PDF24` (без номера); worker по-прежнему перебирает `PDF24` и `PDF24-N`. Поддержка PDFCreator удалена.
- AutoDIM склейка 11: минимумы `MergeLineMinScore` и `MergePairMinScore` по умолчанию подняты до 5 (было 2,5 и 3,5). Схемы `PairScoreVersion="2"` и `LineScoreVersion="4"`: в сохранённых настройках прежние значения этих порогов (и `MergeMinScore`) заменяются умолчаниями один раз. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).

### Fixed

- AutoDIM размещение 14: средний зазор до параллельных стен и размерных линий проверяется по выбранным положениям всех цепочек. Совместные сдвиги, оставляющие недостаточный зазор, отбрасываются; неподвижные соседние линии также защищены от чрезмерного сближения.

- AutoDIM **Copy to Floors**: текст на штатном месте (посередине сегмента) уезжал вдоль сегмента, а сдвиг текста меньше 300 мм терялся. Смещение текста и выноски теперь считается от середины сегмента по привязкам, а не от `Origin`; сегменты сопоставляются по номеру интервала между привязками, а не по `Origin`; смещение вдоль линии до 30 мм (`TextFt`) в оригинале обнуляется, и текст не записывается, если уже стоит в пределах 30 мм от нужной точки. [Перенос](Docs/AutoDimension.md#перенос-размеров-на-этажи-copy-to-floors).
- AutoDIM **Copy to Floors**: стена цели больше не сопоставляется с исходной по линии оси, толщине и центру грани — грань ищется сразу по плоскости и перекрытию поперёк линии. Раньше другой тип/Location Line/длина стены на этаже давали массовый `host-not-found` (127 из 142 цепочек). Ось (`Grid`) пересекается с линией размера и за концами своей 3D-линии. Раскладка текста (надписи, положение текста и выноски) копируется с оригинала. [Перенос](Docs/AutoDimension.md#перенос-размеров-на-этажи-copy-to-floors).
- AutoDIM **`Crowding`**: у кандидата склейки 11 теснота и `LineCrossings` теперь мерятся до порога `MergeLineMinScore`; раньше кандидат создавался без них (0), и тесная склейка проходила порог. Теснотой считаются только линии в диапазоне вдоль линии (проекция внутри `AlongMin…AlongMax`); параллельные на той же оси (≤ 150 мм поперёк) — нет. Расчёт быстрее: отрезки считаются один раз, препятствия дальше 750 мм отсекаются, зажатая подпись завершает расчёт. [Model](Docs/AutoDimension-Model.md#теснота-crowding).
- Воркер: `ExternalEvent.Raise` проверяется, при отказе — повтор по `Idling` и закрытие Revit через 30 с; пропавший TaskFile больше не оставляет headless-процесс открытым. Относительные `filePath`/`resultFilePath` отвергаются.
- Интерактивный PDF больше не пишет `PrintSetting` в модель и не оставляет `PrintToFile`/временный путь: состояние `PrintManager` восстанавливается, скрытые за штампом элементы возвращаются после печати. NWC/IFC/DATA больше не требуют листов.
- PDF24: профиль, оставленный убитым экспортом, распознаётся по pid владельца (или отсутствующему каталогу для старых профилей) и сбрасывается при старте; активный экспорт не трогается. Форма бумаги ждёт общий мьютекс 10 с и переживает `AbandonedMutexException`.
- PDF и `.md` пишутся через временный файл; `FileValidator` ждёт не дольше 120 с; лог параллельного задания с тем же именем получает суффикс ` (1)`; PDF-библиотеки не грузятся на старте Revit.
- AutoDIM: отказ NewDimension больше не повторяется трижды с теми же привязками — сразу пробуется исключение по одной привязке.
- AutoDIM: Run на зависимом виде удаляет только размеры в рамке этого вида. Раньше очистка брала все размеры основного вида и стирала авторазмеры соседних зависимых видов.
- AutoDIM: метка своих размеров пишется в Extensible Storage — у размеров нет параметра «Комментарии», и повторный Run считал все прошлые авторазмеры чужими. Свой размер по осям (Grid) теперь удаляется при следующем Run, а не копится. Размеры прошлых версий без метки спросят подтверждение один раз; их копии по осям — удалить вручную.
- AutoDIM: на этапе 12 плотность и счёт конкурирующих линий обновляются по фактически выбранным граням. На 11 заведомо слабые пары отсекаются до замера осей и упаковки текста; стабильные ключи ссылок кэшируются на прогон и используются при создании размеров. Перепроверка [#114](https://github.com/Yerkebulan777/RevitBIMFusion/issues/114).
- Интерактивный EXPORT больше не удаляет связи в открытой модели (чистка связей — только у воркера на отсоединённой копии).
- PDF24: после экспорта возвращаются прежние значения реестра принтера; настройка принтера внутри `try`, сбой не оставляет принтер в autoSave.
- Результат воркера подставляется через `File.Replace`, без окна, когда файла нет; пропущенный `itextsharp` в интерактивном Revit больше не закрывает Revit; проверка файла экспорта не ждёт 0,5 с перед первой проверкой и повторяет при `UnauthorizedAccessException`.
- WorkerBridge не читает неиспользуемые `commandId` и `options` из task-файла.

### Added

- AutoDIM **`DimLineScore`**: десятый коэффициент `Crowding` — теснота линии на этапах 10 и 11: центры подписей против других линий и осей чужих стен, направление линий не важно; вычитается из `Total`. В DIM.log — `- crowd=…` только при тесноте, в `roomhole-dup` — `crowd проигравшая/победитель`; в отчёте анализа — колонка «Теснота». [Model](Docs/AutoDimension-Model.md#теснота-crowding).
- AutoDIM **07 Сдвиг внутрь помещения**, журнал: строка несёт причину сдвига — `Δperp=+750мм (база500+зазор150+форма100)`: база и ненулевые поправки (`зазор`, `форма`, `короткая` −150); сумма совпадает с `Δperp`. Пишется один раз, при смене причины. [Rooms](Docs/AutoDimension-Rooms.md#07-сдвиг-внутрь-помещения).
- AutoDIM **Settings**: перестановка этапов доступна только в Debug для отладки алгоритма. Release скрывает кнопки порядка и использует порядок из кода даже при загрузке XML с переставленными этапами; флажки выполнения сохраняются.
- AutoDIM **05 Сшивка углов**: отдельный этап сразу после «Границ помещений», до отсева по весу и сдвига внутрь. Сшивает близкие концы линий каждой комнаты при порогах угла 30–120° и зазоре до 300 мм, с проверкой минимальной длины; периметр не участвует. Затем во всех фактических углах текущих осей (включая уже соединённые, Т-стыки и углы вне диапазона сшивания) квадратом `RoomSquareMm` 100 × 100 мм добавляет все найденные валидные Id в уникальные списки обеих линий угла (новые — с причиной `corner`); они видны уже в снимке 05. Поздний `Attach` углы повторно не пробует. Отладка и видимость этапа — отдельные, по умолчанию выключены. [Правила и журнал](Docs/AutoDimension-Rooms.md#05-сшивка-углов).
- AutoDIM log: каждая линия в журналах этапов пишется как `ElementId(tN)` — ElementId слоя и сквозной TraceId; `grep "(tN)"` находит линию на всех этапах (не рисовалась на слое — ElementId ближайшего более раннего слоя; нигде — остаётся `#N`). Неизменённые линии (`same`) тоже несут TraceId.

- AutoDIM **12 Отбор дублей**: выбор победителя среди похожих линий. Пара проходит при |Δдлины| ≤ 500 мм, Δначал и Δконцов ≤ 500 мм, расстоянии поперёк ≤ 3000 мм, строгой параллельности, общих гранях не меньше 50% набора каждой линии и общем Id. Победитель — больший `DimLineScore`, при равенстве — больший `TextMargin`, затем меньший `TraceId`. Проигравшая удаляется только если все её грани уже измеряет победитель и нет пересекающих граней; иначе остаётся. [Rooms](Docs/AutoDimension-Rooms.md#12-отбор-дублей-линий).
- AutoDIM **`DimLineScore`**: девять коэффициентов одной линии — `Gap` (простор вперёд), `OwnWall` (близость к своим стенам, −1…1), `Area`, `Center`, `Density`, `Collision`, `Proportion`, `Length`, `TextMargin`; все считаются вместе на `Score`. Шкалы и пороги — [`Docs/AutoDimension-Model.md`](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- **AUTODIM → Settings → 15 Анализ раскладки** (по умолчанию выключен): после Run пишет секцию в `Documents/RevitBIMFusion/AutoDimensionAnalysis.md`. Показывает ρ, дубли привязок, ряды и пересечения, «Узкие места» по полосам и «Проверку гипотез» H1–H5. Размеры не меняет. Правила — [исторический `AutoDimension-Analysis.md`](https://github.com/Yerkebulan777/RevitBIMFusion/blob/63f9e13006a251a0bb380a4835589fe3e3c9c601/Docs/AutoDimension-Analysis.md); предложение по алгоритму — [`Docs/AutoDimension-Improvement.md`](Docs/AutoDimension-Improvement.md).
- **INFO**: copies category, family and type, ElementId and the main system parameters of the selected model elements to the clipboard, separated by `;`. Empty or unused parameters are omitted. Lines (model and detail) also copy line style and length, each with its parameter name. An empty selection starts a pick. Several elements are sorted by category, type, those parameter values and Id. The closing dialog shows how many elements were copied and how many of each category. Format: [`Docs/ElementInfo.md`](Docs/ElementInfo.md).
- **AUTODIM → Settings**: окно настроек комнат/периметра. 01–10 и 13–14 выполняются всегда; 12 можно выключить. Перестановка 05–10 — только в Debug; Release использует фиксированный порядок. Пороги правятся по этапам. Сохраняет только отличия от умолчаний в `Documents/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml`; Run читает его перед запуском.
- Ribbon **AUTODIM** runs the full plan (H/V dialog, dimensions, hidden snapshots `01`…`15`). AUTODIM shows the Dimensions category before creating dimensions. Прежние слои очищаются при Run.
- Comprehensive test coverage for pure planar geometry and vector predicates.
- WiX 4 per-user MSI (`Installer/`): one signed package per Revit year (`Release.Rxx` → `Output/ru-RU/RevitBIMFusion-*-Revit<year>.msi`), side by side.

### Changed

- AutoDIM: подпись уходит от своего размера не дальше 5 шагов вдоль и 5 рядов поперёк (было 9 и 7): дальний текст плохо читается. Пределы общие для раскладки текста и упаковки текста при склейке (11).
- AutoDIM: счёт линии единый — все девять коэффициентов `DimLineScore` (g o a c d k Proportion Length TextMargin) считаются вместе на `Score` каждой линии, на 11 склейка получает тот же полный счёт после оценки пары. `WallFit` разделён на `Gap` и `OwnWall`; максимум счёта линии 5 → 9, общей суммы склейки 16 → 17. `TextMargin` стал абсолютным запасом перед подписями (`clamp(2 × (запас − Min) / (Max − Min) − 1, −1, 1)`, без подписей — 0) — обычно 1, раньше относительный (обычно 0), поэтому «Мин. счёт результата» и «Мин. счёт линии» стали проходиться легче; сравнение с родителями и размерные линии как препятствия убраны. Полоса отладки 15 — снимок упаковки счёта (`DimLine.TextPacking`); в отчёте анализа девять колонок коэффициентов. Умолчания порогов те же (2,5 / 8,5), но старые значения в XML считают прежнюю шкалу — при загрузке файла без маркера `LineScoreVersion` пороги `MergeLineMinScore` и `MergeMinScore` заменяются умолчаниями. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- AutoDIM: этапы 01–15; 01–10 и 13–14 выполняются всегда, 12 можно выключить; перестановка 05–10 только в Debug. Слои совпадают с этапами, прежние имена очищаются при Run. [Алгоритм](Docs/AutoDimension.md).

- Export **DATA** writes FOP `{RevitFileName}.txt` into `08_DATA` before Markdown (Worker fresh-skip needs both). FOP lives in `DrawingExportModule`; the standalone `ProjectParametersExportModule` project is gone. `DataExportProcessor` owns FOP and Markdown construction.
- MSI is per-user and installs to `%APPDATA%\Autodesk\Revit\Addins\<year>\` — the same folder as F5 deploy and uninstall. A leftover `%ProgramData%` `.addin` is removed on install so Revit does not dual-load.

### Removed

- Ribbon **AUTODIM** stage buttons (**01**…**13**, **14 Dims**, **Rooms**). Layer, Dimensions and Rooms visibility stays in **Settings**.
- `VerticalReinforcementModule` scaffolding and the ribbon **Wall Reinforcement** button (module was not implemented beyond the shell).
- Ribbon button **Export Project Parameters** — FOP is part of Export DATA.

---

## [0.4.0-beta] - 2026-09-08

### Added

- **AutoDimensionModule:**
  - Automated exterior building perimeter dimensioning via flood-fill occupancy grid (`GridFloodFill`), 5-layer facade pack traversal, and outer face offset.
  - Automated interior room boundary dimensioning with IFC finish contours, weight resolution (`BoundaryWeight`), collinear gap closing, inward offset, and duplicate culling.
  - Analytical text layout engine (`TextLayoutEngine`, `TextLayoutShortGroups`) using font metrics and multi-tiered first-fit placement without `TextNote` overhead.
  - Native Revit API `Outline` collision detection and safe leader configuration (`DIM_LEADER = 1` + `HasLeader`).
  - Unit tests suite in `AutoDimensionModule.Tests` targeting `net8.0` with 190+ test cases.
- **ProjectParametersExportModule:**
  - Dedicated module for exporting project shared parameters to Revit standard Shared Parameters (FOP) text file.
- **VerticalReinforcementModule (Scaffolding):**
  - Structural foundation and domain models (`WallReinforcementPlan`, rebar schedules) for wall vertical reinforcement.

### Changed

- AutoDIM: DimPairScore разделён на свойства исходной пары (до 7) и DimMergeScore результата (до 5, включая TextMargin; DensityRows — только диагностика). Свойства пары считаются один раз на перебор осей; ReachShare относится к выбору кандидата. Действующие суммы и пороги сохранены. Объединение DimLineScore с DimMergeScore и пороги 5 / 3 / 8 описаны как [неутверждённое предложение](Docs/AutoDimension-Model.md#планируемое-объединение-оценки-линии-и-результата).

- **DrawingExportModule:**
  - Enforced strict "no partial success" invariant across all formats (PDF, DWG, NWC, IFC, DATA).
  - Isolated temp directories using `%TEMP%/RBF-{GUID}` per export batch.
  - Sheet ordering synchronized with Revit Project Browser using natural alphanumeric sort (`SheetBrowserSorter`).
- **WorkerBridge:**
  - Refined clean log discarding policy (`LogManager.ShutdownAndDiscardIfClean`): per-task logs are pruned if no warnings or errors were logged.
  - Hardened kill semantics and fail-fast checks (`AbortOnIncompleteDeploy`) during startup.

---

## [0.3.0] - 2026-08-15

### Added

- **Parallel PDF Printing:**
  - Virtual printer pool management with system-wide mutexes (`Global\VirtualPrinter{Name}`).
  - Automated cloning and port binding scripts for `PDF24` in `Docs/PDF24-Scripts/`.
  - Multiple format grouping (A0–A4 GOST/ISO + extended formats) and paper size management.
- **Multi-Format Export:**
  - DWG export with sheet-batch file management.
  - NWC export with dedicated 3D view lifecycle management.
  - IFC2x3 export in background transaction.
  - DATA export generating structured Markdown summaries of sheets and model categories.

---

## [0.2.0] - 2026-07-20

### Added

- **WorkerBridge Subsystem:**
  - Headless execution engine invoked via `REVITBIMFUSION_TASK_FILE` environment variable.
  - One-shot `Idling` to `ExternalEvent` transition for UI-thread view activation during batch exports.
  - XML task contract (`TaskFile.schema.xsd` / `ResultFile.schema.xsd`) for orchestrator integration.
  - Automatic error formatting and structured error mapping (`ResultFileMapper`).

---

## [0.1.0] - 2026-06-01

### Added

- **Core Add-In Infrastructure:**
  - Initial solution scaffolding targeting Revit 2019 (`net47`), Revit 2023–2024 (`net48`), and Revit 2025–2026 (`net8.0-windows`).
  - PolySharp integration for unified C# 12+ syntax across all target frameworks.
  - Custom `AssemblyResolver` ensuring dependency loading prior to logging and UI startup.
  - Revit ribbon panel builder (`RibbonPanelBuilder`) with dynamic command resolution.
  - Synchronous structured file logger (`AppLogger`, `LogManager`).
