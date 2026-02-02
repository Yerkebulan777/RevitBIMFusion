# Apartography Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- Resolve active document and build analysis context.
- Initialization stage: load room mappings, collect levels, detect stair points.
- For each level with an active phase: collect rooms and doors, build room graph.
- Detect corridors, group and classify rooms, and assign apartment numbers.
- Result stage: flatten residential groups into final room list and log counts.
