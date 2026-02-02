# PdfTableExtractor Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- Load writable text parameters from the active document.
- User picks a PDF; workflow converts PDF tables to Excel via conversion service.
- Validate extraction results and show summary or errors.
- When applying, read mark/value pairs from Excel.
- External event updates target parameter on matching elements and returns stats.
