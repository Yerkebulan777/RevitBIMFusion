# ExportModule Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- Validate active document and that it is saved; otherwise cancel.
- Build ExportRequest from document metadata and settings.
- Show export configuration dialog; if cancelled, return.
- For each selected format (PDF/DWG/NWC), run ExportCoordinator -> processor.
- Summarize results, show dialog, optionally open output folder.
- On exception, copy details to clipboard and return failed.
