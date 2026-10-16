# Separate corner stitching stage

**Goal / spec:** User request: run corner stitching immediately after room boundaries, renumber every stage and update the documentation. Preserve the pending default range 30–120° and early skipping of Invisible.

**Architecture:** Keep existing DimStep values and XML names; add CornerJoin = 17. Give it UI/layer number 05, shift existing UI stages 05–15 to 06–16, and retire their former layer names through DimLineStyles.Previous. Run StitchCorners as the first default room step instead of inside RoomMerge. Existing Debug reordering rules remain available.

**Constraints:** C# 14, Debug.R23/net48; pure tests net8.0. Existing pending changes belong to the user and must be preserved. No Revit restart or deployment in this change without the rebuild request.

## Tasks

- [x] Add failing tests for contiguous UI numbering, CornerJoin before Weight, old XML migration, independent debug/visibility, and corner diagnostics on their own layer.
- [x] Add stage catalog entry and layer/color; migrate old layer names; move thresholds and dispatch; preserve existing XML loading and Debug ordering.
- [x] Update tests and all stage documentation/links, including DimLine lifecycle and module AGENTS; verify each documented stage matches the catalog.
- [x] Run net8.0 tests in Debug and Release, build R19/R23/R26 with warnings as errors, check diff and graph, then review the complete change.

## Review focus

- Old XML missing CornerJoin inserts it before the original first room step.
- Independent CornerJoin debug never follows RoomMerge debug accidentally.
- Old debug lines are still found for cleanup after renumbering.
- Corner stitching retains Invisible and minimum-length guards before weight filtering.
- UI and layer numbering agree while serialized DimStep identifiers remain stable.

## Verification

- Debug and Release: 1549 tests passed in each configuration.
- Module builds: Debug.R19, Debug.R23, Debug.R26 with -warnaserror succeeded.
- Documentation: 254 fragment links validated; independent defect-first review found no findings.
- Revit UI/run and installed add-in deployment remain unverified.

## Follow-up: corner BoundaryElementId probes

User requested the existing 100×100 mm square search on every actual corner at stage 05, including already connected corners.

- [x] Add red/green tests for stitched/already-connected corners, 15°/45°/90°, angled T joints, foreign Id rejection, Invisible and parallel/unconnected endpoints.
- [x] Run StitchCorners then AttachIds at stage 05; probe current axes at CutZ in both incident orientations, cache per line/vertex, retain neighbor-host validation and corner adoption reason.
- [x] Remove late chord-based corner re-probing and ownership mapping from final Attach; retain PerpendicularOnly cleanup and Outline witnesses.
- [x] Associate RoomSquareMm with stage 05; update lifecycle, Id rules, settings and corner-probe diagnostics.
- [x] Run full tests and builds, inspect graph and obtain a read-only follow-up review.

Follow-up verification: 1558 tests passed in each of Debug and Release; Debug.R19, Debug.R23 and Debug.R26 module builds with -warnaserror succeeded. Read-only review found no findings; documentation fragment links validated (255). GitNexus detect_changes completed without partial/truncated results (102 changed symbols, 396 affected processes, critical aggregate risk across the full pending stage refactor); indexed process coverage itself is bounded. Revit execution and installed add-in deployment remain unverified.
