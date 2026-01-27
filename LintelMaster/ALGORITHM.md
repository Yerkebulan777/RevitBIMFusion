# LintelMaster Algorithm

## Command flow
- Collect lintel family instances (StructuralFraming) by symbol name.
- For each lintel, get parent opening, host wall thickness, and door/window size.
- Convert sizes to mm and create SizeKey; group lintels by SizeKey.
- Merge small groups using GroupMerger tolerance and similarity weighting.
- Assign merged group keys back to lintel data for tagging or marking.
