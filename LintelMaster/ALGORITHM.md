# LintelMaster Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- Collect lintel family instances (StructuralFraming) by symbol name.
- For each lintel, get parent opening, host wall thickness, and door/window size.
- Convert sizes to mm and create SizeKey; group lintels by SizeKey.
- Merge small groups using GroupMerger tolerance and similarity weighting.
- Assign merged group keys back to lintel data for tagging or marking.
