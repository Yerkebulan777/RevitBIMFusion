# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- AutoDIM **`DimLineScore`** is now a sum of five shares, each 0…1, higher is better: line weight (Insulation 1 … Invisible 0, a merge takes the mean of both lines), `WallGapMm` (500 → 0, 5000 or no wall → 1), isoperimetric area (square 2.5 m² → 0, 25 m² → 1, no rooms 0.5), room-centre distance to the line (0 → 1, 5000 mm → 0, the farthest room counts, no rooms 0.5) and face density (1 at `ReferenceBestSpacingMm`, 1000 mm, and sparser; 0 at ten times that density; linear between), also stored as `DimLine.ReferencesPerMetre` and logged as `refs/m=`. Stored in `DimLine.Score` and logged as `score=`. **09 Выбор победителя** compares the sums. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#счёт-dimlinescore).
- **AUTODIM → Settings → 14 Анализ** (on by default): after a run, measures text density (ρ = total label width / chain length), duplicated witness references between parallel chains (an opening of a common wall dimensioned from both rooms), dimension and witness line crossings and spare text rows. Writes one section per file and view to `Documents/RevitBIMFusion/AutoDimensionAnalysis.md` (replaced on a re-run, other files appended) with a summary table on top. Does not change lines or dimensions. Rules, found defects and the proposed algorithm: [`Docs/AutoDimension-Analysis.md`](Docs/AutoDimension-Analysis.md).
- **INFO**: copies category, family and type, ElementId and the main system parameters of the selected model elements to the clipboard, separated by `;`. Empty or unused parameters are omitted. Lines (model and detail) also copy line style and length, each with its parameter name. An empty selection starts a pick. Several elements are sorted by category, type, those parameter values and Id. The closing dialog shows how many elements were copied and how many of each category. Format: [`Docs/ElementInfo.md`](Docs/ElementInfo.md).
- **AUTODIM → Settings**: a settings window for the room/perimeter algorithm. Steps `04`…`11` can be switched off and reordered within their group (per-room `04`–`05`, whole-plan `06`–`11`); every `DimensionThresholds` value is editable per step, with range checks, per-value reset and search. Saved to `Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml` (only values that differ from the defaults) and read at the start of each run.
- Ribbon **AUTODIM** runs the full plan (H/V dialog, dimensions, hidden snapshots `01`…`11` and `13 DIM Text`). AUTODIM shows the Dimensions category before creating dimensions. The former **13 Cull** layer and the previous `08 DIM Nested`…`12 DIM Extra` are removed on the next run.
- Comprehensive test coverage for pure planar geometry and vector predicates.
- WiX 4 per-user MSI (`Installer/`): one signed package per Revit year (`Release.Rxx` → `Output/ru-RU/RevitBIMFusion-*-Revit<year>.msi`), side by side.

### Changed
- AutoDIM **08 Жадная склейка**: the “room ahead of the new axis” rule (`MergeMinWallGapMm`, foreign wall, forward ray, log `wallgap`) is replaced by `MergeNestedWallGapMm` (500 mm). The new axis must stay at least that far from the axis of any parallel wall nested in its length (each wall end may overhang the line by at most `CollinearGapMm`); side and whether the wall is one of the pair’s own walls do not matter. No such wall — the pair joins. Log: `near-wall <wall Id> <mm><<limit>`. Facing normals still pick the side with more room to any parallel wall, and the joined line stores `WallGapMm` to any wall. A saved `MergeMinWallGapMm` is ignored.
- AutoDIM **08 Жадная склейка**: nesting and continuation now place the new axis like a merge — on the farther line first, on the middle when the farther breaks a wall rule, and the pair stays two lines when both fail. Before, nesting and continuation always took the middle. Log kinds: `nest`, `join`, `merge`, each with `-mid` for the middle axis.
- AutoDIM **08 Жадная склейка**: the wall-axis rule now reads the line's own walls — every wall in its unique `BoundaryElementId` list (own and adopted Ids, any thickness, curtain walls included). The new axis must stay within `SameShiftWallAxisMm` / `OppositeShiftWallAxisMm` of the axis of **each** own wall parallel to the line, for both lines of the pair; perpendicular walls do not count, no parallel own wall — the pair joins. The nearest-parallel-axis stamp and the "already past the limit" exception are gone from room merge; perimeter offset still uses `WallAxes` with `ParallelWallAxisMm`. Log: `wall-axis #<line> <wall Id> <mm>><limit>`. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#от-своих-стен).
- AutoDIM **08 Жадная склейка**: when the farthest axis of a join breaks a wall rule (own walls, new-axis `WallGapMm`), the join retries on the middle axis; logged with `-mid` (`nest-mid`, `join-mid`, `merge-mid`), a pair that fails both logs `far <rule> mid <rule>`.
- AutoDIM **08 Жадная склейка** is greedier: a line now takes the join that can still take the most of its other valid neighbours (reach), then the higher `DimLineScore`; before, the best score alone could consume a neighbour and push the axis out of reach of the rest. The rules are unchanged. The `08 DIM CrossMerge` log now has a row per line: the chosen join with its reach and score, the losing alternatives (`alt`), and every parallel neighbour that did not join with the first rule it broke (`miss #n perp 1820>1725`, `along`, `behind-walls`, `wall-axis`, `near-wall`), plus `dense, out of pass` and `no parallel neighbours` summaries. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#08-жадная-склейка).
- AutoDIM steps are renumbered to the default order: **09 Выбор победителя** (`09 DIM Winner`), **10 Дотягивание концов** (`10 DIM Extend`), **11 Дубли граней** (`11 DIM DupRef`), **12 Размеры**, **13 Эталон** (`13 DIM Text`), **14 Анализ**. Layers are `01`…`11` and `13`. The layers `11 DIM Winner`, `12 DIM Extend`, `13 DIM DupRef` and `15 DIM Text` are removed on the next run; saved settings are read by step name and need no change. The plan group is `07`–`10`.
- AutoDIM **08 Жадная склейка** replaces **08 Слияние попутных**, **09 Вложение попутных** and **10 Продолжение вдоль** with one greedy pass. Each line, least dense first, takes the neighbour (continuation, nesting or merge) whose joined line scores highest; the join goes to the end of the queue. All variants use the former stage-08 thresholds; nesting keeps the `CollinearGapMm` end overhang; shift normals may face either way. Lines with mean face spacing ≤ `ReferenceCriticalSpacingMm` (300 mm) are not merged. Saved `Nested` / `Continue` steps and `ContinueCollinearPerpMm` are ignored; the `09 DIM Nested` / `10 DIM Continue` layers are removed on the next run.
- AutoDIM **10 Продолжение**: the new axis no longer has to keep `WallGapMm` ≥ `MergeMinWallGapMm` (the threshold now applies to **07 Слияние** only), and `ContinueCollinearPerpMm` defaults to 300 mm (was 400). A source line still may not cross a wall on its way to the midpoint. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#10-продолжение-вдоль).
- AutoDIM **11 Встречные**: a pair uses the same nested span as **08** (overlapping projections, `|Δperp|` ≤ `FilterPairMaxPerpMm`, a shorter line covered by parallel walls between them stays), with shift normals facing each other. The ±1000 mm end limit (`OppositeAlongMm`) is removed. The survivor axis still does not move. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#09-встречные-вложенные).
- AutoDIM **08 Вложенные**: a shorter line stays separate when parallel walls between the pair together cover it. Gaps between those walls and each end overhang of the shorter line may be at most `CollinearGapMm` (500 mm); the exact threshold still counts as covered. A wall beyond the shorter line, or a larger gap, does not block the merge. When the two lines have the same length, a wall covering either one blocks the merge. A short line exactly on the wall axis still merges. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#08-попутные-вложенные).
- AutoDIM **10 Продолжение**: lines with opposite normals now merge into one axis at the midpoint instead of two lines both moved there; the shift normal points to the side with more room to the nearest wall. Every stage-10 merge now requires the new axis `WallGapMm` ≥ `MergeMinWallGapMm` (as **07 Слияние**) and no source line may cross a wall on its way to the midpoint. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#10-продолжение-вдоль).
- Markdown tables moved to `CommonUtils.MarkdownTable`; the DATA export uses it and now escapes `|` in names. `MarkdownDocument` (sections, atomic save) is used by the AutoDIM analysis report.
- AutoDIM **07 Слияние** and **09 Дотягивание** swap places: merge now runs before nested absorption and extend. The layers are `07 DIM CrossMerge` and `09 DIM Extend`; the old `07 DIM Extend` and `09 DIM CrossMerge` are removed on the next run. A saved step order (`<Steps Order="2">`) is migrated once — Extend and CrossMerge swap; new files store `<Steps Order="3">`.
- AutoDIM **08 Вложенные** (`08 DIM Nested`) is a reorderable plan step, greedy, default between **07 Слияние** and **09 Дотягивание**, before Id attach. The longer line stays on its axis and extends to the outer ends of the pair. `FilterPairMaxPerpMm` is its perp gap; `FilterLengthToleranceMm` stays on **10 Встречные** only.
- AutoDIM **06 Offset** and **07 Extend** swap places: Offset now runs per room (group `04`–`06`) and Extend over the whole plan (group `07`–`09`), after the shift. Layers are `06 DIM Offset` / `07 DIM Extend`; the old `06 DIM Extend` / `07 DIM Offset` are removed on the next run.
- AutoDIM **09 Слияние**: \|Δperp\| depends on weight (Insulation 1500, RoomHole 1000, Brickwork 750, Auxiliary 500 mm; mixed pair — average) plus `SameRoomMergePerpExtraMm` (500 mm) when both lines share a room. Gap merge runs only when the normals point the same way. Along gap is `CollinearGapMm` (default 500 mm) for every weight. `FilterLengthToleranceMm` default is 500 mm. `MergePerpMm` and `PerimeterMergePerpMm` are removed; saved values of those names are ignored. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#07-слияние-попутных).
- AutoDIM merged lines keep the priority weight and a unique Id list of both.
- AutoDIM **09 Слияние** and **10 Встречные** no longer move a merged axis across a wall: each source line may shift at most its own `WallGapMm` − `MergeMinWallGapMm`. Before, the ray behind the new axis did not see the crossed wall, and chained merges could drift ~4 m into the next room.
- AutoDIM log: a merge lists its source lines from earlier snapshots (intermediate merges expanded); absorbed lines no longer repeat as `drop`; unchanged lines and real drops are one row per layer. Rooms and perimeter are compared separately, so a snapshot that does not draw the perimeter no longer reports it as dropped.
- AutoDIM no longer reads «Группа модели»: only `WallKind.Curtain` is a curtain
  (a basic wall in «Витражи» is an ordinary wall).
  Wall weight, first match: stacked ≥ 50 mm → Brickwork;
  ≤ 50 mm and not stacked → Insulation;
  ≤ 100 mm with one insulation layer → Insulation;
  ≤ 300 mm and ≥ 2 layers → Brickwork;
  thicker than 100 mm: empty «Материал несущих конструкций» or a name
  containing «кладка» → Brickwork, «бетон» → Auxiliary;
  otherwise Auxiliary.
  Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#вес-грани-boundaryweight).
- **AUTODIM → Settings**: `AutoDimensionAlgorithm.xml` writes `<Steps>` only when the step order or enabled steps differ from the defaults, like thresholds and visibility, and stores its version (`<Steps Order="3">`). A file saved without it (when Opposite ran before CrossMerge by default) gets Opposite moved right after CrossMerge once on load; a file with `Order="2"` gets Extend and CrossMerge swapped once; a current order is kept as is.
- AutoDIM **05 Склейка**: parallel same-side lines of one room merge when both the along gap and \|Δperp\| are within `CollinearGapMm` (500 mm). The axis is the midpoint; the weight is the better of the two. Weight-based Δperp and the RoomHole ×3 along gap do not apply. Scraps at or below `PreMergeMinSegmentLengthMm` (100 mm) are still dropped. **09 Слияние** and **10 Встречные** keep their run order; the layers are now `09 DIM CrossMerge` and `10 DIM Opposite`. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#05-склейка-линий).
- AutoDIM `Встречные`, shared wall: a line is dropped only if the winner covers it along the axis (end overhang ≤ `FilterLengthToleranceMm`, 500 mm). The winner takes the Id, not the length, so a line that `Слияние` built across several rooms is no longer lost to a short opposite line of one room. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#10-встречные).
- AutoDIM **09 Слияние**: the merged axis is only the farther line along the normal. The floor of half the standard offset from the source faces is removed.
- AutoDIM `Слияние` (gap merge of room and perimeter lines) and `Встречные` (opposite lines continuing one straight line): the merged line now lies on the farther of the pair along the longer line's normal instead of the length-weighted midline. A pair merges only if the merged line's `WallGapMm`, measured before merging, is at least `MergeMinWallGapMm` (1500 mm, new setting); otherwise both lines stay. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#07-слияние-попутных).
- AutoDIM perimeter (`01 DIM Contour`): when the fallback stitch (`WallContourTipStitcher`) joins the tips of two non-parallel wall axes, both sides now end at the axes' intersection. Previously each side stopped at its projection of the gap midpoint, so the corner stayed open and a short skewed gap connector was drawn across it; after the shift to the outer face that connector could not join the side along the wall and left a gap. Parallel axes (a facade step) keep the connector. Details: [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md).
- AutoDIM: `DimLine` keeps one side vector. `Perpendicular` points into what the line measures: the room for room lines (as before), the building for perimeter lines (was the formal `Z × Direction`). `OutwardNormal` is removed; the perimeter offset, the `01`/`02` snapshot tick and the perimeter dimension text use `−Perpendicular`. Text still shifts out of the building for the perimeter and into the room for rooms; ticks are unchanged. The logged `n=` sign and `PerpOffset` of a perimeter line may flip, and its `WallGapMm` now probes into the building instead of an arbitrary side (log only: perimeter lines never reach the pair scoring). Details: [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md).
- AutoDIM perimeter (`01 DIM Contour`): `PerimeterContourGuideMinWidthMm` default drops from 50 to 25 mm, so 50 mm insulation walls count as walls and the contour follows their outer face. The same threshold still decides which layers are cladding for alignment and axis merging. A value saved in `AutoDimensionAlgorithm.xml` keeps overriding the default. Details: [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md).
- **AUTODIM** no longer selects the exterior perimeter elements after a run; the current selection is left as is. `PlanDimensionCoordinator.Execute` takes only the view.
- AutoDIM perimeter (`01 DIM Contour`): each side now sits on the outer face of the outermost parallel wall (≥ 50 mm thick, within 500 mm of the side and overlapping it along its length), not of the longest one, provided that wall is at least `PerimeterContourGuideMinLengthMm` (1000 mm, new setting) long; when every candidate is shorter, the longest one sets the face. A shorter wall standing further out no longer leaves the contour inside the building; a wall that only touches the side's end does not move it. Details: [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md).
- AutoDIM dimension text: a text whose segment lies in a room now tries to stay in that room first. Any free slot inside the room — on the line or in a row, on either side — beats every slot outside; the usual order (own side, chain end along the line first, nearer row) applies within each group. A stack column that would leave the room yields to the text's own slot inside. Previously the side of the line and the along-the-line slots of a chain end came before the room. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: the middle text of an odd run of short dimensions first follows a neighbor with the same value (e.g. `175 · 175 · 200`: the middle `175` stacks with the other `175`, lengths within 0.5 mm). Otherwise, when the run touches one chain end, it goes toward that end (its row above the chain-end text, which sits on the line), whatever the character counts. Previously it followed the neighbor with the same number of characters, which could send it away from the free space with a long leader (e.g. `300 · 250 · 50` at the chain end: `250` stacked over `300` instead of going above `50`). Runs in the middle of a chain are unchanged. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: collision checks use the real rotated text box instead of its X/Y bounding box. A diagonal dimension's text box now lies along the dimension line; overlap is tested with the separating axis theorem. Kept dimensions' text and walls or columns rotated off X/Y are rotated obstacles too (straight walls along their location line, columns along the instance X axis, extents from view geometry). The `15 DIM Text` contour draws that rotated box. Axis-aligned layouts are unchanged. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: a single short dimension between two long ones now searches along the dimension line first, like a chain end, toward the longer neighbor (more free room there); with equal neighbors it shifts away from the chain center. The opposite side is checked too: if a free slot there needs a smaller along shift, the text takes it; equal shifts go toward the longer neighbor. It used to go straight to the raised rows. Rows, collisions and stacking are unchanged. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: the reference box width adapts to the text length — the reference takes as many characters as the text has, from 2 (`50`) to 5 (`12000`); longer texts use 5. With `ValueOverride` set, the reference uses the exact length of the visible text (no 2–5 bounds). An empty or unreadable text gets no reference: it is not laid out and is not an obstacle. The length counts the visible text: the value (or `ValueOverride`, when set) plus `Prefix` and `Suffix`, when set. Applied when the box is created, for new and kept dimensions; the box also gets 0.05 font height of clearance in front and behind, as above and below. The rest of the layout just uses the new W. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: every run of short dimensions (between long ones or chain ends) now splits from its own center — the first half shifts toward the chain start, the second half toward the chain end (runs in the middle used to all shift toward the end). The middle of an odd run joins the stack column of the neighbor with the same character count; otherwise it shifts away from the center of the whole chain. Chain ends, rows, collisions and stacking rules are unchanged. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: shorts next to the chain start now shift toward the start with it (a run of shorts shares one along direction: the run at the start goes to the start, runs in the middle and at the end go to the end; a chain of shorts only is split in half). The chain edge (first/last segment of the whole chain) searches along the dimension line first; the group edge (first-placed short of a run) anchors the stack column but searches rows. Each run is placed from its own edge. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM dimension text: a short text at the start of a chain now shifts along the dimension line outward past the start, and a short text at the end — outward past the end (both used to shift toward the end). An edge text stays on the dimension line whenever one of its along slots is free, even if that slot leaves the room; the chain-start text no longer joins the same-length column. Details: [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md).
- AutoDIM **07 Cross** also absorbs a same-side line nested inside a longer one (the former **09 Nested** rules: end overhang ≤ 300 mm, perpendicular gap ≤ 1500 mm, axis at the farther offset). **08 Weight** stays its own snapshot after that merge. Settings lists one **CrossMerge** step and shows both threshold groups on it; a saved step named `Nested` is ignored. The layer `09 DIM Nested` is removed on the next run. The settings window and ribbon no longer refer to steps `04`–`13`.
- AutoDIM **11 Opposite**: every opposite pair (shared wall and cover) must be closer than `OppositePairMaxPerpMm` (was `NestedSameElementsMaxGapMm`) across the axis; the default drops from 3000 to 1500 mm. A value saved under the old name in `AutoDimensionAlgorithm.xml` is ignored. `DIM.log` names each line by the ElementId of its last DetailLine instead of `#TraceId`.
- **AUTODIM → Settings**: every step has an enable checkbox (Contour, Perim, Finish and Dimensions stay checked and disabled) and a second checkbox for visibility after the run (line layer or the Dimensions category). A **Rooms** checkbox sets room-category visibility. Order numbers are read-only and renumber when ▲ ▼ moves a step. Settings save replaces the file atomically.
- **AUTODIM → Settings**: **Apply** is the only save button (Ctrl+S). If step order, enabled steps or thresholds changed, it reruns **Run** on the active view with the saved H/V types and no dialog (the dialog opens only if a saved type is missing; the run removes the previous AUTODIM lines and unlocked dimensions); if only visibility changed, it sets visibility on the view without a run. **Save** is gone.
- **AUTODIM** is a pulldown like **EXPORT** (same icon): **Run** and **Settings**.
- **08 Weight** is its own snapshot after **07 Cross** and before **09 Nested**. `DropShort` still runs on the merged line (`MinLengthMmForWeight`); **07** keeps the short lines so the cull can be compared. Layers from Nested onward shift by one: `09 DIM Nested` … `13 DIM Extra`. The previous `08 DIM Nested` … `12 DIM Extra` and the old `13 DIM Cull` are removed on the next run.
- **10 Extend:** insulation, brickwork and auxiliary ends with no transverse wall reach the nearest grid axis within 3000 mm (`RoomHoleGridPriorityMm`); with no axis in that range the end grows by 150 mm. A wall beyond half the line length still leaves the end where it is. A room hole with neither a wall nor a grid grows by the same 150 mm; a grid that already crosses the line still holds the nearer end.
- `WallGapMm` is the minimum perpendicular gap at the joints of 1500 mm stations along the line, excluding the two ends. A line shorter than 3000 mm is measured at its midpoint. Extend recomputes the gap whenever either end moves.
- AutoDIM no longer enables wall Room Bounding; room contours are taken from the project as-is.
- AutoDIM logs each `DimLineScore` pair on one DIM.log line (`#12>#34 holes gap … ref/m … area … mean …`): wall gap, reference density and the smallest room area with each share, then the mean that picks the winner. A missing wall is `gap na`; it counts as 10 % above the neighbour's gap.
- AutoDIM step 09 Opposite: the winner of a pair (Holes, Shared, Extra) is picked by `DimLineScore`, the mean of three normalized differences: `WallGapMm`, reference density (`DimensionReferenceDensity` — the dimension references a line would pass to `NewDimension`, per metre of its real length) and the smallest isoperimetric area among the line's rooms. A tie (|mean| < 0.02) keeps both lines. Dimension placement inside each group is ordered by the same reference density.
- Each DimLine step is its own hidden line style (`03 DIM Finish`…`13 DIM Extra`), with a 50 mm tick along the facing normal. Short finish pieces stay through the local room merge; a line still ≤ 100 mm after that merge is dropped (`DropBelowPreMerge`). Longer segments without ElementId stay Invisible until **08 Weight**.
- Min lengths run at **08 Weight** immediately after the **07 Cross** snapshot (`MinLengthMmForWeight`), so short collinear pieces from different rooms can join first and stay visible on **07**. The threshold sees the merged line before **09 Nested** and **10 Extend**. Insulation kept always, RoomHole 300 mm, Brickwork 500 mm, Auxiliary 3500 mm; Invisible dropped always. A diagonal (direction not ±X or ±Y) shorter than 500 mm is dropped at any weight; a stricter weight threshold still applies. `DimLine.Weight` is the highest priority among segments: 1 Insulation, 2 RoomHole, 3 Brickwork, 4 Auxiliary, 5 Invisible.
- AutoDIM folds former `Finish` weight into `Brickwork` (groups «Отделка»/«Фасады»). Unlabeled walls ≤ 50 mm thick resolve as `Insulation`.
- Export **DATA** writes FOP `{RevitFileName}.txt` into `08_DATA` before Markdown (Worker fresh-skip needs both). FOP lives in `DrawingExportModule`; the standalone `ProjectParametersExportModule` project is gone. `DataExportProcessor` owns FOP and Markdown construction.
- Streamlined project documentation across all modules with strict language separation (English root, Russian module guides).
- MSI is per-user and installs to `%APPDATA%\Autodesk\Revit\Addins\<year>\` — the same folder as F5 deploy and uninstall. A leftover `%ProgramData%` `.addin` is removed on install so Revit does not dual-load.

### Removed
- AutoDIM **08 Жадная склейка**: the shift margin (each line may move toward the new axis at most its `WallGapMm` − `MergeMinWallGapMm`, log `shift`). Only the new axis keeps `WallGapMm` ≥ `MergeMinWallGapMm`.
- Ribbon **AUTODIM** stage buttons (**01**…**13**, **14 Dims**, **Rooms**). Layer, Dimensions and Rooms visibility stays in **Settings**.
- `VerticalReinforcementModule` scaffolding and the ribbon **Wall Reinforcement** button (module was not implemented beyond the shell).
- Ribbon button **Export Project Parameters** — FOP is part of Export DATA.

### Fixed
- AutoDIM nested absorption (`MergeNested`) moved the shared axis to the farthest absorbed line without checking walls, so a merged line could jump across a wall. It now applies the same wall checks as gap merge; a nested line whose shift would cross a wall stays separate.
- AutoDIM perimeter (`01 DIM Contour`): on a stepped facade a side could land on the inner face of the wall. The outward side was probed 25 mm from the side, always inside the wall's stamp in the flood-fill grid, so it fell back to the contour centroid, which flips on concave steps. The probe now steps outward cell by cell from points along the side and takes the side whose outside cell is nearer; the centroid is only a fallback when the grid cannot decide. That side becomes the contour's `OutwardNormal`: the 1000 mm offset (`02 DIM Perim`) uses it instead of probing again, so offset and face always agree.
- AutoDIM perimeter snapshots `01`/`02`: the 50 mm direction tick now points out of the building. It used to point against the normal (inward on `02`, and on `01` along an arbitrary side). Room snapshots are unchanged.
- Revit 2019 build: `RoomLineWallExtender` no longer uses the `HashSet(int)` constructor, which net47 lacks (CS1503).
- Worker DWG fresh-skip now checks every `*.dwg` in `{Base}/02_DWG/{relative}/{RevitFileName}/` instead of a non-existent `{RevitFileName}.dwg`.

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
