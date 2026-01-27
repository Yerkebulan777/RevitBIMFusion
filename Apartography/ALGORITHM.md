# Apartography Algorithm

## Command flow
- Resolve active document and build analysis context.
- Initialization stage: load room mappings, collect levels, detect stair points.
- For each level with an active phase: collect rooms and doors, build room graph.
- Detect corridors, group and classify rooms, and assign apartment numbers.
- Result stage: flatten residential groups into final room list and log counts.
