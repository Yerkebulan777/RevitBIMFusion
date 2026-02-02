# ResaveGuard Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- Compute project root and normalize the current file path.
- Enumerate RevitLinkType elements and skip duplicate links.
- For unloaded links, search for matching file paths (cached) and load if found.
- Record link info and log load results.
- Resave the document with OptimizedRevitFileHelper and report outcome.
