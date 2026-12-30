# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **ClashWorks** opens the 3D view at the report's clash point when the local element is missing or has no geometry in the active model, matching the report's shared or internal coordinates to the link elements or nearby model geometry. [ClashWorks](Docs/ClashWorks.md#модели-и-связи).

### Changed

- **AutoDIM** moves labels that ended up in row 3 or farther to the nearest free spot once all labels are placed, so a narrow gap next to the segment is no longer skipped. The label stays at least one text width aside, does not leave its own side of the dimension line, and never goes past row 3 on the other side. [Text layout](Docs/AutoDimension-TextLayout.md#порядок-прохода).
- **AutoDIM** lets a label leader cross a dimension line whose own text was moved along it; such a line used to block the free spots behind it and sent short labels to the other side. [Text layout](Docs/AutoDimension-TextLayout.md#занято).
- **AutoDIM** tries rows 2 and 3 on the other side of the dimension line, with the same reach along the line as on its own side, before moving a short label or a column of labels to rows 4 and 5, so a label stays closer to its segment. [Text layout](Docs/AutoDimension-TextLayout.md#роли).
- **AutoDIM** builds room lines in one stage, `04 Линии помещений`, instead of five (04–08); the later stages are renumbered 05–10. Old stage layers are removed on the next run and their visibility carries over. The journal no longer shows line-by-line changes between the room steps, and layer 04 no longer repeats the perimeter. Dimensions are unchanged. [AutoDIM](Docs/AutoDimension.md#этапы).
- **NWC, IFC and VRPACK export** rolls back everything it changes in the model: imported DWG and images are no longer deleted for good, hidden elements and view settings return, a view created for the export does not stay, and `3DNavisView` is no longer deleted. A view template keeps its detail level and display style. Masses and lines are hidden element by element. The supply valve key `клапан_приточный` is found anywhere in the family or type name, and the log counts hidden elements by reason and lists every supply valve with its category and hidden state. The ClashWorks review view, copied from the Navisworks view, shows every hidden 3D (model category) element on the copy. [Export](Docs/Export.md#не-листовые-форматы-nwc-ifc-data).
- **ClashWorks** has one edge margin for walls and floors, 500 mm by default: an opening keeps that far from the ends of a wall and from the outer edges of a floor. The two saved margins are ignored, so every user starts at 500 mm. [ClashWorks](Docs/ClashWorks.md#пороги).
- **ClashWorks** treats a pipe or duct as running along a floor slab up to 25° from level (was 5°), so steeper runs than before get no opening. An opening task that reaches 2.5 mm or less into a wall or floor now only touches it (was 1 mm). A recheck does not make an opening smaller when the axis of a straight run lying along the slab crosses it, or such a run is recorded on it; the opening can still grow. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** no longer has a separate excess setting: how much too large an existing opening may be and still be made smaller, per side, is the merge gap (150 mm by default). A saved excess factor is ignored. [ClashWorks](Docs/ClashWorks.md#пороги).
- **ClashWorks** makes openings in walls and floors 50 mm thick or more by default (was 100 mm). Settings already saved keep their value. [ClashWorks](Docs/ClashWorks.md#пороги).
- **ClashWorks** checks a wall fix with one tolerance of 2.5 % for volumes and areas (was 1 % and, for a profile trim, 5 %), so fewer mitred overlaps are trimmed by profile. [ClashWorks](Docs/ClashWorks.md).

### Fixed

- **ClashWorks** turns a floor opening or task with the section of a rectangular or oval duct or cable tray, upright or leaning. Before, one turned in plan could get an opening larger than needed, or be refused by its diagonal. An opening made earlier for such a run at any other angle than the new one, or 90° to it, now counts as turned and is not merged with. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** takes a floor task turned by 90° into account. Before, it was skipped, so a new task could overlap it. [ClashWorks](Docs/ClashWorks.md).

## [0.5.4157-beta] - 2026-12-29

### Added

- **ClashWorks** has a **Подкрашивать** checkbox next to **Настройки** (on by default) to turn off red, green and yellow element highlighting in the 3D view without losing isolation or the cyan opening preview. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** has three new thresholds in **Настройки → Параметры**: the smallest diagonal of an opening or task (defaults to 150 mm), and its distance from the ends of a wall and from the outer edges of a floor (off, 0, by default). An opening that breaks one is refused without a status change. The parameters are regrouped by subject. [ClashWorks](Docs/ClashWorks.md#пороги).
- **ClashWorks** takes a full model path in the report's path column as binding: the link comes only from that file, and a same-name link from another folder is neither loaded nor used. Reports without a full path behave as before. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** has an **Изолировать** checkbox next to the **Настройки** button: the 3D view keeps only the open clash and the local elements within three merge thresholds (450 mm by default) of the clash point, temporarily; the linked element stays as the green overlay. The checkbox is enabled and the isolation applied only after the clash zone zoom, like the correction buttons, and its value is kept for the next clash. [ClashWorks](Docs/ClashWorks.md).
- **NWC, IFC and VRPACK export** leaves out pipes and ducts, flexible ones included, and conduits whose nominal diameter or larger side is 50 mm or less, and fittings and accessories with every connector within 50 mm, with their insulation. Cable trays stay. The export runs on a temporary view copy, so it no longer needs a view to be free in a workshared model. [Export](Docs/Export.md#не-листовые-форматы-nwc-ifc-data).
- **ClashWorks** cuts an opening to the size of a Generic Model or Mechanical Equipment without connectors of a link that itself clashes with the wall or floor: it is taken as an opening task when it is a single box along the opening axes, in any design option; one of another shape is refused without a status change. It need not go through the wall or floor: reaching into it is enough. A task next to the clash is taken only when it goes through or its middle is inside, so one of another wall or slab is left alone. Opening creation, update, merge, and recheck share one geometry-only rule regardless of clash type or tag, collecting the same local zone whether started from a link task or an MEP service: task alone uses its size without clearance; service without a task uses full clearance; service inside a task averages each side where the task is smaller than the cleared box (otherwise keeps the task); service extending past or within the merge gap of a task uses full clearance and includes the task. Recheck also counts untagged primary-option cuboid link tasks passing through an opening or task. When no element is found at the clash point, the log lists what stands there and why it was rejected. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** makes openings and tasks only for plumbing, HVAC and Mechanical Equipment with connectors. Cable tray and conduit clashes, and pipes, ducts and equipment that do not go through the wall or floor, are refused and marked «Активн.» when no opening or task is in place. An opening task holding such an element, or a pipe or duct running along a slab, still gets its opening, and the preview names the element. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** makes no opening or task for a pipe or duct, fitting and accessory included, running along a floor slab (within 5° of level), and does not widen an existing opening for one. Such a clash is marked «Активн.» in the report automatically, when its row is selected and at the end of auto-fix; several selected rows are written together once all are checked. [ClashWorks](Docs/ClashWorks.md).
- **NWC, IFC and VRPACK export** hides Mechanical Equipment whose type name starts with `клапан_приточный` during the export. Elements cut off by the view's section box are now hidden too, and the export is cancelled when hiding fails. [Export](Docs/Export.md#не-листовые-форматы-nwc-ifc-data).
- **ClashWorks** takes any element of the link that clashes with the local one at the clash point when the report names a family type that has no instance left in the link; auto-fix lists the clashes fixed with such a substitute, or any other, in its summary. Messages and tooltips are shorter and plainer. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** wall and floor groups are split by the type name of the linked element as well as by the mark prefix. The type is read from the report path; each type has its own row and stays in **Вручную** until a group is chosen. Saved prefix rules now apply only to clashes inside the model; linked elements without a readable type get their own **(тип не прочитан)** row, and an element retyped since the export is not fixed until the new type is in **Авто**. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** keeps all fix settings — mode, task family type, auto-fix mark-resolved, thresholds (clearances, rounding, limits), and wall/floor groups — in one **Настройки** window with **Параметры** and **Группы конструкций** tabs that stays open during the review; **Сохранить** on either tab validates and saves both tabs together and closes the window on success, threshold and mode changes recalculate the selected clash, and **По умолчанию** restores default parameters. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** fixes a single clash of a basic wall with a wall or floor from **Исправить → Исправить стену**: the same join and trim as in auto-fix, regardless of the group; **Локальная конструкция** shows **Подрезка** for such a pair. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** auto-fix resolves a clash of two basic walls of the active model by joining their geometry; no opening is made. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** wall and floor group «Вырезать» is renamed to «Авто»; saved rules are kept. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** rechecks the size of existing openings and tasks: it finds every pipe, duct, tray and equipment running through one, in the model and its links, and offers **Обновить** when the opening is smaller than they need, or larger by up to 150 mm on each side; a larger one is never made smaller, merging included, and neither is one holding a pipe or duct that ends inside the wall or floor. All links of the model's building section are now loaded with the report for that, and links are no longer unloaded when a report is chosen; while one is not loaded, no opening is made smaller, and the preview names it. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** **Пометить решённым** works when the report element of a loaded link is not found: the clash counts as resolved if nothing of that link, insulation included, intersects the local element within 300 mm of the clash point. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** takes a matching element of the link standing within 300 mm of the clash point when the report ID is not found, and says so under the snapshot, where the opening summary now sits. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** does not place, update or merge an opening or task when the diagonal of the clash, opening or task exceeds 1500 mm (one shared limit); it is left to be done by hand. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** treats a box-shaped Generic Model or Mechanical Equipment family in a loaded link, reaching into the wall or slab at any depth, as the opening task of a clash: no second task is created, and an opening is cut to its size, not tighter than the clearance. The rounding step of opening sizes now defaults to 10 mm; a saved setting is kept. [ClashWorks](Docs/ClashWorks.md).
- **Revit links** whose name ends in «отсоединено» are no longer added, and are deleted together with same-name duplicate links and repeated placements of a link at the same point: during export tasks and when ClashWorks imports or switches a report. [ClashWorks](Docs/ClashWorks.md).
- **AutoDIM log**: the `dimension=` row now carries the line's final `score=` breakdown (`g o a sd md cl p m cr`), so a line that was never compared with another candidate (a single surviving axis) still shows its StepDensity and MeanDensity.
- AutoDIM: the **Own elements** rule (renamed from «Свои стены») now covers columns. The axis of a merge or pair stays within `OwnWallMaxMm` of a column's location point, and the own-element score uses the same distance. [Merging](Docs/AutoDimension-Merging.md#от-своих-элементов).
- **NWC, IFC and VRPACK export** deletes imported DWG files (and imported JPG, JPEG and BMP images) before exporting, as RESAVE does; linked files stay. The imports are removed from the open model for good. If a DWG import cannot be deleted, the export is cancelled. Linked CAD (Link CAD) and elements with `#` or `временные` in the name are hidden on the shared 3D service view `3DNavisView` for all three formats and stay hidden (VRPACK now hides by name like NWC and IFC). If a linked CAD stays visible, the export is cancelled. [Export](Docs/Export.md#не-листовые-форматы-nwc-ifc-data).
- **AUTODIM → Settings**: the stage list ends with row **15 Dimension visibility**, laid out like the stages (execution reflects the Dimensions group, session-only debug unlocks visibility). Its visibility checkbox shows the current visibility of the Dimensions category on the active view and toggles the category on the view and its template after Apply. The state lives in the view and is not saved to XML. [Settings](Docs/AutoDimension.md#настройки-алгоритма-settings).
- AutoDIM: a short visible wall (30–150 mm thick, at most 1500 mm long, no openings) that continues a wall of the same thickness (±5 mm, any type) end to end counts as part of that wall. The run sees one longer wall for outlines, gap walls and crossings, and the model is not changed. Dimensions still reference the real wall the dimension line meets. End faces at the joint are not references. [Wall lists](Docs/AutoDimension-Model.md#списки-стен).
- **ClashWorks** imports tabular Navisworks HTML reports, focuses clashes in a Revit 3D view, and remembers local resolutions. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** rechecks model intersections before marking report rows resolved. Preview results are invalidated when settings change, and selection checks retry when Revit is busy. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** enables **Пометить решённым** as soon as it verifies that all layers are clear. Clicking it checks the model again before writing the report. Manual fixes and activity changes require a zoom to the clash zone, checked again on click. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** keeps **Пометить решённым** and **Задание/Отверстие актуально** available when you switch views after showing a clash, and **Сделать активной** returns a shown resolved clash to work. [ClashWorks](Docs/ClashWorks.md).
- **RESAVE** deletes imported DWG files and imported JPG, JPEG and BMP images before the purge; linked files stay. [Contract](Docs/BimPluginContract.md#resave).
- **RESAVE** purges unused elements before saving, including loaded but unplaced families and types; unplaced attached detail group types are not deleted directly, but can go with an unused parent model group type. Deleted items are listed in the task log. Materials and material assets are purged too; Revit 2019–2023 uses internal API methods for them. [Contract](Docs/BimPluginContract.md#resave).
- **COPY ID** (ribbon command): copies the class name and ElementId of the selected elements to the clipboard (`{ClassName} ElementId: {Id}`). With no selection, it starts a pick. Format: [ElementInfo](Docs/ElementInfo.md).
- **AUTODIM → Settings**: window for room and perimeter thresholds. Stages 12, 13 and 14 can be turned off individually. Only values that differ from the defaults are saved to `Documents/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml`.
- **AUTODIM stages**:
  - **05 Corner stitching** runs right after room boundaries. It joins nearby line ends at room corners (angles 30–120°, gap up to 300 mm). [Rules](Docs/AutoDimension-Rooms.md#сшивка-углов).
  - **10 Duplicate removal** keeps the stronger of two similar lines by full score. A line is removed only when the remaining lines fully cover it. [Rules](Docs/AutoDimension-Rooms.md#отбор-дублей-по-граням).
- **`DimLineScore`** has a tenth coefficient, `Crowding`: label density and crossings with other lines. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- **AutoDIM log**: each line is logged as `ElementId(tN)`, where `tN` is a trace ID that stays the same across stages. Use `grep "(tN)"` to follow one line.
- Ribbon **AUTODIM** runs the full plan: H/V dialog, dimensions, and hidden snapshot layers. Previous layers are cleared at the start of each run.
- WixSharp installer from Nice3point RevitTemplates. The Russian-language wizard installs one per-user MSI per Revit year.

### Changed

- **ClashWorks** the **Коллизии** window now shrinks to 480 wide, so it can be snapped to half of the screen; in a narrow window the side panel moves under the table. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks**: the excess an existing opening may have and still be made smaller is set as a multiple of the clearance of the service in the clash (the largest one for a link task) (3 by default, 150 mm at 50 mm) instead of millimetres. A previously saved millimetre value is not carried over. [ClashWorks](Docs/ClashWorks.md).
- The third version number of the MSI and its DLLs is the git commit count (`0.5.4112`); only `major.minor` is edited by hand.
- **ClashWorks** looks for a missing link first in the folders of the section its model name points to (`VK01` → `III_4_VK`), then in every subfolder of that section, instead of the RVT folders of all sections. A model stored under another section is no longer found when the project has its own section folder. Revit `_backup` folders are skipped. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** reads a report into memory at once and parses it there: the file is busy only during the read itself, and Navisworks can re-export it while it is parsed. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** internals, with no change of behaviour: the refusals of the opening rules are decided in one place over measured facts (`ClashOpeningRules`), in the same order for the preview, the press and the auto-fix; statuses are written into the report by one status writer, whose failed writes get one log line each; and what the review window waits for is owned by one module, so its busy checks and its progress line cannot disagree. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** has separate **По статусу** and **По группам** filters, aligned above the snapshot. Both filters can be used together. [ClashWorks](Docs/ClashWorks.md).

- **AutoDIM `MeanDensity`** now scores the mean segment length of the chain (span of faces / segments): −1 at ≤ `MeanSegmentWorstMm` (100 mm), +1 at ≥ `MeanSegmentBestMm` (1000 mm), linear between (0 at 550 mm). Segments under `MinDimensionMm` (30 mm) are not counted, and stage 09 re-measures it on the selected faces like StepDensity. Faces per metre of line length counted empty line tails as room. Settings `MeanDensityBestFacesPerMeter` and `MeanDensityWorstFacesPerMeter` are replaced. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- **AutoDIM merge axis** of a same-shift pair is rejected when it sits more than 1500 mm (`MergeBehindParentMaxMm`, fixed, not a setting) behind both parents; log `behind-parent <mm>><limit>`. Only shifted axes can trigger it, including the wall shift at stage 08. [Merging](Docs/AutoDimension-Merging.md#не-ближе-стены-вдоль-линии).

- **AutoDIM opposing-normal merge minimum**: merging two lines with opposing shift normals on stages 11 and 12 now requires a rounded mean line/pair score of at least 1 (still respecting a higher `MergeLineMinScore`). [Rooms](Docs/AutoDimension-Rooms.md#07-склейка-по-всему-плану), [Merging](Docs/AutoDimension-Merging.md#жадная-склейка).
- **ClashWorks** opens correction settings from **Исправить** below the snapshot. The panel keeps validation messages and both actions visible while scrolling. **Пометить решённым** is available only inside this panel. [ClashWorks](Docs/ClashWorks.md).

- **ClashWorks task family** reaches 100 mm beyond each face of its host, in walls as well as slabs (slabs had 50 mm, walls none). An existing task without the overhang is offered an update at the next preview. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks and 3D export views**: isometric 3D views created by `ViewHelper.CreateIsometric3DView` (the clash review view `3DNavisView`) are set to the Fine detail level.
- AutoDIM: walls on both sides of a line are checked one by one against `OwnWallMaxMm` (1500 mm); the wall-to-wall span across the axis is gone from merging, hand-off, duplicate adoption and the own-wall score (the score uses the farthest wall). When a line takes faces from a duplicate, or two lines merge (stages 08, 09), faces on opposite sides of its axis must stay at least 500 mm apart along the line (`side-segment` in the log). [Rules](Docs/AutoDimension-Merging.md#от-своих-элементов).
- **AutoDIM `Rooms` pair score** uses the midpoint of a line without rooms and the nearest room center on the other line. The score runs linearly from +1 at 1000 mm or less to −1 at 10000 mm or more. Two lines without rooms score −1. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- **AutoDIM final merge**: final collinear merges are no longer rolled back by the stage-13 whole-view forecast; merged lines proceed to stage 14.
- **Worker export of structural models** (`_KJ`, `_KR`, `_KG`) keeps loaded structural links as well as electrical ones. Before, only electrical links stayed.
- **NWC, IFC and VRPACK export** take the 3D view with `Navisworks` in its name (`3D_Navisworks` first; templates and perspective views do not count). Without such a view, a `3D_Navisworks` view is created, with the `Navisworks` 3D view template when the model has one and without a template otherwise, and stays in the model (a worker run does not save the model); a perspective view holding that name is renamed to `3D_Navisworks_персп`. They fail at once when that view cannot be created, listing the model's non-perspective 3D views in the error (personal `{3D - …}` views are skipped). An existing `Navisworks` view gets that template assigned too, and the export fails when it cannot be assigned. The view is opened and activated as ClashWorks does with its review view, and its section box and crop are turned off. A temporary copy without the view template and temporary hide/isolate is exported. The outdated `3DNavisView` is deleted, and ClashWorks creates it anew. [Export](Docs/Export.md).
- **AutoDIM `OwnWall` score**: the default score is +1 at 150 mm or less and −1 at 1500 mm or more, with linear interpolation in between. Saved threshold overrides still apply. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- **AutoDIM merge score minimums**: `MergePairMinScore` and `MergeLineMinScore` now default to 0 (were 1) — pairs and merged lines with a non-negative score pass the stage-11 gate, so end-to-end chains of different rooms (pair score around 0.9) merge without tuning. Explicitly saved values are kept. Stage-12 duplicate merge still requires a score strictly greater than 1. Merge counts can change, so compare a run with the previous log. [Merging](Docs/AutoDimension-Merging.md#жадная-склейка).
- **AutoDIM `Common` pair score**: near-parallel lines whose ends are joined within `CommonEndTouchMm` (new setting, default 50 mm, range 0–3000) count as sharing a common geometric face, so `Common` takes its maximum (+1). The check uses the same along-axis ends gap (`MergeFrame.EndsGapMm`) and the same tolerance as the stage-12 fallback that admits merge candidates without a shared face — one method and one knob for stages 11 and 12; at the default 50 mm, the stage-12 cutoff stays the same. Equal-length lines use the smaller gap projected along either axis, and the new Common bonus can change which equidistant candidate merges first. The gap is always logged in the Common details as `geo=<mm>mm`. [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore), [Rooms](Docs/AutoDimension-Rooms.md#08-отбор-граней-и-склейка).
- **AutoDIM near faces**: `FacePickMm` is 30 mm (was 50 mm); faces collapse only when closer than it, measured in whole mm. Two sides of one wall (gap = wall thickness ±1 mm) are never collapsed, so a thin insulation wall (even under 30 mm) keeps both faces in the dimension. Chains that merged with faces 30–50 mm apart may now keep both faces. [Rules](Docs/AutoDimension.md).
- **AutoDIM log**: the `dimension=` row marks a host that kept one face and lost another as `miss <host>=face-<reason>@<mm>/t<thickness> vs <neighbours> own <siblings>`. `corner-probe` rows are written only for probes with no hits.
- **AutoDIM stage 14 (final merge)**: parallel lines up to `MergeMaxPerpMm` apart merge onto the axis of the longer line; the 250 mm step rule is gone for the merge, and the clearance ahead must cover the shift length. The 50 mm tolerance `CollinearSameLineMm` is removed everywhere, so own-wall and wall-block checks now apply to every merge pair. Lines that merged before in place may now shift away from a wall or stay apart. The stage 13 journal records why a pair with coinciding faces was not merged (`merge skipped: …`).
- **AutoDIM сдвиг внутрь помещения (этап 07)**: доп. сдвиг (доля зазора до оси стены) даётся только линиям весов `Insulation`, `RoomHole` и `Brickwork` длиннее 500 мм и короче 3000 мм или `Auxiliary` в тех же границах снизу, но короче 1500 мм — при прежних условиях площади (> 5 м²) и зазора (≥ 1500 мм). Доля `RoomOffsetExtraGapShare` увеличена с 5 % до 10 %, результат ограничен 500 мм (`RoomOffsetExtraMaxMm`) и округляется до 50 мм. У длинных линий и линий короче 500 мм доп. сдвига больше нет; сдвиги и склейки могут измениться — сравните прогон с прежним логом. [Rooms](Docs/AutoDimension-Rooms.md#сдвиг-внутрь-помещения).
- **AutoDIM merge (stage 12)**: each merged candidate line is scored in full right after the axis normal is chosen — `Area`, `StepDensity` and `Crowding` (crowding and line crossings measured against the current line set) now join the merge gate and the winner choice; only `Collision` stays out of the line gate and affects the sum alone. The cheap upper bound stays optimistic over the unmeasured coefficients. The axis ladder accepts the midpoint or parent axis when its line score reaches 7 of the new gate ceiling 8, and a tie between the midpoint and a parent axis keeps the midpoint unless one parent clearly outscores the other. Merge outcomes can change; saved `MergeLineMinScore`/`MergePairMinScore` reset to the defaults once (`ScoreVersion="2"`). [Merging](Docs/AutoDimension-Merging.md#жадная-склейка), [Model](Docs/AutoDimension-Model.md#счёт-dimlinescore).
- **AutoDIM merge follow-up**: the `ForMerge` score mode is deleted — the optimistic merge bound is built by `DimLineScore.MergeUpperBound` next to the gate sum (`GateCeiling`), the ladder bar derives from the ceiling, and stage-12 `stay` reasons always print the full factor list (the short merge breakdown is gone). Candidate crowding now scans neighbour lines as far as the wall frame does (up to the candidate line length, not just 1500 mm), matching the final rescoring.
- **AutoDIM stage 09** renamed «Пары и передача Id». Parallel-wall Ids are no longer stripped; each parallel wall goes to the line nearest to it (so walls on both sides can reach different lines) that fully covers the line within `ParallelWallAxisMaxMm` (3000 mm, `SmallRoomIdHandOffMm` is removed): any other line for rooms up to 7 m2, a line without rooms (perimeter) for bigger rooms. Both lines get their weight re-elected. `SmallRoomWinnerMaxAreaM2` is removed. A line whose Ids are all parallel keeps them.
- **AutoDIM stage 09**: for rooms above the pair threshold (`SmallRoomWinnerKeepIdsMaxAreaM2`, default 7 m²) the stage only logs `skip-pairs <m2> m2`; stripping insulation Ids and weight recalculation were removed. [Rooms](Docs/AutoDimension-Rooms.md#05-отбор-дублей-линий).
- **AutoDIM дотягивание концов (этап 11)**: перенесён из группы шагов помещения в группу плана (после 10, до склейки). Этапы перенумерованы: 09 Пары малого помещения, 10 Отбор дублей линий, 11 Дотягивание концов, 12 Склейка по всему плану. Дотягивание получило отдельный флажок выполнения в Settings и сохранение в XML (`<Step Name="Extend" Enabled="false"/>`).
- **AutoDIM дотягивание концов**: работа с `Grid` ограничена весами `RoomHole` и `Brickwork` (для `Insulation` и `Auxiliary` остаётся только дотяг до стен). Ось `Grid` впереди берётся только у линий короче `ReachMaxMm` (3000 мм, «Макс. длина линии для Grid»); максимальное расстояние до оси `Grid` впереди задано по весу — до 3000 мм для `RoomHole` и до 1500 мм для `Brickwork`. У длинных линий и неподходящих весов квадрат цели и хвост дотяга к `Grid` не строятся — часть reach-Id (включая саму ось) и `EnteredRooms` исчезает, результаты склейки могут измениться; сравните прогон с прежним логом. Для пересекающей `Grid` (без стены, ближе цели впереди или при её отсутствии, для `RoomHole` и `Brickwork`) снято ограничение расстояния от конца линии; дотяг до стен не изменился. Пороги `ReachMinWidthMm` (50 мм) и `WallAxisMinWidthMm` (30 мм) объединены в один `WallMinWidthMm` (30 мм): стены-цели на конце и квадрат дотяга теперь берут стены толще 30 мм — перегородки 30–50 мм дают новые привязки; сохранённое значение старого имени сбрасывается в порог по умолчанию. [Rooms](Docs/AutoDimension-Rooms.md#06-дотягивание-концов).
- **AutoDIM отбор дублей граней (этап 13)**: в проход по граням добавлен отбор по среднему счёту — средний счёт считается один раз по первому снимку, обрабатываются только цепочки, чей текущий счёт строго меньше среднего; при равных счётах или без счёта проверяются все. Пары двух неотобранных цепочек пропускаются; в смешанной паре проиграть может и неотобранная цепочка. Исходы отбора могут измениться — сравните прогон с прежним логом. [Rooms](Docs/AutoDimension-Rooms.md#единый-жадный-цикл).
- **AutoDIM `Gap` score**: scaled from −1 (≤ 300 mm) to +1 (≥ 3000 mm or no wall ahead), with linear interpolation.
- **AutoDIM `Center` score**: moved from single line score to `DimPairScore` as 2D Euclidean distance between line midpoints (+1 at ≤ 1000 mm, −1 at ≥ 10000 mm). Room centroid calculation removed from `RoomRef`.
- **AutoDIM `MeanDensity`**: added global face density coefficient on line length ($\rho = N / L_{\text{м}}$, +1 at ≤ 0.5 faces/m to −1 at ≥ 5.0 faces/m). Local density renamed to `StepDensity`. Settings schema version bumped to `LineScoreVersion="10"` and `PairScoreVersion="6"`.
- **AutoDIM `Mass` score**: the `Length` coefficient is renamed to `Mass` and now averages the length share and the weight share (`BoundaryWeight`: Insulation +1, RoomHole +0.5, Brickwork 0, Auxiliary −0.5, Invisible −1; unknown weight counts as Invisible). Log tags `len=` → `mass=` and `l=` → `m=`. Merge outcomes can change, so compare a run with the previous log.
- **AutoDIM merge (stage 11)**: two thresholds are checked in order. A candidate pair must reach `MergePairMinScore` (default 1, range 0–3). Then the merged line must reach `MergeLineMinScore` (default 1, range 0–3). Among the candidates that pass, the merge with the higher line-plus-pair score is chosen. `MergeResultMinScore` was removed. Saved thresholds from older score versions are replaced by the defaults once. Merge counts can change, so compare a run with the previous log.
- **AutoDIM placement (stage 14)**: shifts only along the normal, in fixed 250 mm steps, up to 1000 mm from the original position. Half steps and per-row positions were removed. `PlanAxisRows` sets the number of 250 mm steps.
- **AutoDIM `Proportion` score**: a smooth curve that peaks at the golden ratio (φ:1), instead of falling linearly to zero.
- **AutoDIM `WallBetween`**: a linear factor from −1 to 1. The `WallBetweenMaxMm` setting was removed, and any saved value is ignored.
- **AutoDIM label offset**: a label stays within 5 steps along and 5 rows across from its dimension. The same limits apply to text layout and to text packing during merge.
- **AutoDIM Copy to Floors**: a non-wall host (column, family) snaps to the nearest wall face, so the copied value can differ from the source (the log shows a warning). A wall-axis reference without a flat face is placed on the nearest face of the target. A dimension already on the same line counts as existing. A failing chain is skipped alone; the others are still created. [Copy to Floors](Docs/AutoDimension.md#перенос-размеров-на-этажи-copy-to-floors).
- **Worker export** no longer copies the RVT to `%TEMP%\RBF-{GUID}`. The model opens detached and closes without saving. Revit loads links itself, as in normal work. Unloaded links are removed, and that removal no longer adds a `warningMessage`. DATA export takes the model name from the task instead of `Document.PathName`.
- **DATA export** writes the FOP shared-parameter file `{RevitFileName}.txt` into `08_DATA`, before the Markdown. The standalone `ProjectParametersExportModule` project was removed.
- **PDF paper size** is applied again through a temporary `PrintSetting` (named `RBF …`), which is removed after export. Without it, sheets printed with blank paper margins.
- **PDF button** prints only through the standard `PDF24` printer (no number). The worker still tries `PDF24` and `PDF24-N`. PDFCreator support was removed.
- **Log names** contain the Revit process ID. If the Documents path is too long, the log goes to `%TEMP%/RevitBIMFusion/`.
- **MSI** installs per user to `%APPDATA%\Autodesk\Revit\Addins\<year>\`, the same folder as F5 deploy and uninstall. Install removes a leftover `%ProgramData%` `.addin`, so Revit does not load the add-in twice.

### Fixed

- **ClashWorks** finds a substitute when the opening is already cut and nothing clashes at the point: the nearest matching pipe, duct, cable tray, conduit or equipment with connectors that does not touch your element stands in for the removed one, or a task of the link when there is none. With a substitute, the button that only records «Исправлено» for an opening already in place checks the intersection first. The message that the link has no elements of the reported type remains when there is no such element within 300 mm or two are equally near. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** no longer fails on a pipe or duct when part of it, such as its insulation, lies wholly outside the wall or slab: the opening is measured from what is inside. If nothing is inside, the preview says why there is no opening. If the opening cannot be calculated for an unexpected reason, the clash is still shown and zoomed, and the log names it. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** suggests opening a report again when it cannot be read, as Navisworks may still be writing it.
- **ClashWorks** shows the new snapshot after a Navisworks re-export that keeps the file name; WPF could show the cached old one.
- **ClashWorks** removes the outline of the clashing volume right after an opening is cut or a wall is fixed; it used to stay until the next zoom.

- **ClashWorks** names statuses as Navisworks does (Новый, Активн., Проанализировано, Подтверждено, Исправлено). The «Без статуса» filter is gone: rows with an unrecognized status are always listed. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks** no longer hides an unresolved duct or pipe row under an insulation row whose status is filtered out, and no longer drops a highlighted neighbour when Revit fails to compute its intersection with the link. [ClashWorks](Docs/ClashWorks.md).
- **FAMVAL** says in the dialog and in `warningMessage` when no BI Design project, or more than one, matches the model code. The worker log is now `{model}_validation.log`, so models in one folder no longer overwrite each other's log, and a failed log copy no longer fails the task.
- A **headless** Revit whose add-in fails to start writes a failed ResultFile and closes instead of staying open.

- AutoDIM merge: the cheap line upper bound now counts `Collision` as +1, so a candidate whose perpendicular walls lift the full `Collision` is no longer pruned by the bound before its full score is measured. The bound total is `Ceiling`.
- **ClashWorks** rolls back a new family placement if the host volume does not decrease and tries a native opening in a separate transaction. Revit cut failures for the new instance also trigger this retry after rollback. Updates must leave cut faces generated by the existing family. Openings use the host workset and preserve the host’s assembly membership. [ClashWorks](Docs/ClashWorks.md).

- **ClashWorks** highlights the whole chain of local neighbours that penetrate the same linked element, including branches. A neighbour joins the chain when it is connected to an element already in it, or comes within 10 mm of it (pipe sides are compared by axis and diameter). Neighbours whose clashes with that linked element are all resolved are skipped, and the chain does not continue through them. Distant pipes crossing the same wall stay uncoloured.
- **Worker** headless runs no longer leave a `RevitBIMFusion pid-{PID}.log` after every task. The handler no longer calls `LogManager.Shutdown` before the kill, so the document-close warning lands in the task log (`Logs/{COMMAND}/…`), whose logger stays alive until the process dies, instead of recreating a startup-named log that nothing discards. [Contract](Docs/BimPluginContract.md#запуск-и-завершение).
- **PDF** merge no longer fails with `BadImageFormatException` (`CefSharp.Core.Runtime.dll`) when another add-in, such as FamilyManager, has a faulty `AssemblyResolve` handler. iTextSharp is pinned to 5.5.13.4: 5.5.13.5 references `itext.commons`, which its package does not ship.
- **ClashWorks** removes the highlight and selects the next unresolved clash after marking one resolved, and keeps the view, model selection and review tab unchanged. Zoom, clipping and graphic overrides run in a dedicated review view. Before placing a task or an opening, ClashWorks looks for one that is already there: a task or opening that covers the clash only needs the report entry (the button marks the clash resolved at once), while a misplaced or too small one is corrected in place. A task matched by geometry must belong to the phase of the review view. The module logs to `Logs/CLASH/`. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks screenshots**: the panel shows the clash screenshots that Navisworks stores in a folder next to the report (`../<report> Images/…`). The reader rejected the `..` folder, so every screenshot was reported missing. One folder listing answers all the clashes of a test instead of a file check per clash. A bundled family without an editable size parameter is rejected with the instance's lengths in the log line. The rectangular wall opening accepts both `BI_высота` and `BI_проем_высота` as its height parameter: project copies of the family and the bundled `.rfa` name it differently. [ClashWorks](Docs/ClashWorks.md).
- **Worker**: the result of `ExternalEvent.Raise` is checked. If it fails, the worker retries on `Idling`, and Revit closes after 30 s. A missing TaskFile no longer leaves a headless process open. Relative `filePath` and `resultFilePath` values are rejected.
- **Interactive PDF** no longer writes `PrintSetting` into the model or leaves `PrintToFile` or a temp path behind. The `PrintManager` state is restored. Elements hidden behind the title block are shown again after printing. NWC, IFC and DATA no longer require sheets.
- **PDF24**: a profile left behind by a killed export is detected by its owner PID (or by a missing folder, for old profiles) and reset at start-up. An active export is not touched. Printer registry values are restored after export. The paper-size step waits up to 10 s for the shared mutex and survives `AbandonedMutexException`.
- **PDF and `.md` files** are written through a temp file. `FileValidator` waits at most 120 s. A parallel job with the same log name gets a ` (1)` suffix. PDF libraries are no longer loaded at Revit start-up.
- **Result and export files**: the worker result is written with `File.Replace`, so there is never a moment without a file. Export file validation no longer waits 0.5 s before its first check, and it retries on `UnauthorizedAccessException`. A missing `itextsharp` no longer closes interactive Revit.
- **Interactive EXPORT** no longer deletes links in the open model. Link cleanup happens only in the worker, on a detached copy.
- **AutoDIM**: a failed `NewDimension` is no longer retried three times with the same references. The next attempt uses one reference at a time.
- **AutoDIM Run** on a dependent view deletes only dimensions inside that view's frame. Before, it also erased the auto-dimensions of other dependent views.
- **AutoDIM own dimensions** are tagged in Extensible Storage, because dimensions have no Comments parameter. Re-running no longer treats all earlier auto-dimensions as foreign. Dimensions from older versions without the tag ask for confirmation once. Their Grid copies must be removed by hand. An own Grid dimension is removed on the next Run instead of accumulating.
- **AutoDIM Copy to Floors**: text at its usual position (middle of the segment) no longer drifts along the segment, and small text shifts are no longer lost. Text offset is measured from the segment midpoint, not `Origin`. Text within 30 mm of its target point is not rewritten. Target walls are matched by plane and by overlap across the line, not by axis line, thickness and face centre. This removes mass `host-not-found` failures on floors where a wall's type, Location Line or length differs. Layout (labels, text position, leader) is copied from the source. [Copy to Floors](Docs/AutoDimension.md#перенос-размеров-на-этажи-copy-to-floors).
- **AutoDIM stage 12** updates density and line scores from the faces actually chosen.
- **AutoDIM stage 14** checks the average gap to parallel walls and dimension lines against the chosen positions of all chains. Shifts that leave too small a gap are dropped.

### Removed

- **Export fresh-skip (Worker)**: an export task always runs again; the add-in no longer compares outputs against the source RVT. Freshness control moved to the Telegram bot, and the redundant `OutputFreshness` helper with the DWG `.rbf-dwg-export-complete` marker is deleted; the next DWG export deletes leftover marker files from existing export folders. Manual export is unchanged — it never skipped. [Export](Docs/Export.md), [Contract](Docs/BimPluginContract.md).
- **ClashWorks GloryHole task path**: round openings and the four «Пересечение_…» task families are gone; ClashWorks now places only the bundled «Задание на отверстие» family, which ships for Revit 2023+. Together with the new version policy (Revit 2019 exports only), **ClashWorks requires Revit 2023 or newer**. GloryHole tasks already in a model are left alone: the plugin neither recognizes, updates, merges nor deletes them. [ClashWorks](Docs/ClashWorks.md).
- **ClashWorks auto-resolve after create**: the `AutoResolveBox` setting is gone; resolve an issue explicitly after creating a task. [ClashWorks](Docs/ClashWorks.md).
- Ribbon **AUTODIM** stage buttons (**01**…**13**, **14 Dims**, **Rooms**). Layer, Dimensions and Rooms visibility is still set in **Settings**.
- `VerticalReinforcementModule` scaffolding and the ribbon **Wall Reinforcement** button. The module was never implemented beyond the shell.
- Ribbon **Export Project Parameters** button. FOP export is part of DATA export.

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

- AutoDIM: `DimPairScore` is split into properties of the source pair (up to 7) and `DimMergeScore` for the result (up to 5, including TextMargin; DensityRows is for diagnostics only). Pair properties are computed once per axis search. ReachShare applies to candidate choice. Current totals and thresholds are kept.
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
