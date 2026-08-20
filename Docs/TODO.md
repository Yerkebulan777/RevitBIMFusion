# Backlog

Only unresolved work belongs here. Completed implementation history is available in Git.

## Correctness

- Align printed sheet bounds with the title block on representative Revit projects.
- [PDF] `Dispatcher.Invoke(ApplicationIdle)` заменил `WinForms.DoEvents` для settle UI перед `SubmitPrint`. WPF-очередь может не прокачать native WM_PAINT Revit — сдвиг контента в PDF под нагрузкой. Проверить на типовых проектах (2019/2023/2026): в `Logs/PDF/{RevitFileName} PDF.log` строка `Sheet {номер}: UI settle {ElapsedMs} ms`. `ElapsedMs` ≪ 250 → Invoke вернулся сразу, очередь не ждали; сдвиг в PDF при ~250 мс → вернуть DoEvents или качать HWND главного окна Revit.
- Validate NWC geometry, coordinates, links, and parameters against known-good Navisworks output.
- [NWC] Add Navisworks exporter availability check in `NwcExportProcessor.CanExport` (avoids cryptic `InvalidOperationException`).
- [NWC] Use `GetSafeFileName(asciiOnly: true)` for NWC output filename.
- [NWC] For pre-existing 3D views (not created by export): save and restore initial DetailLevel/DisplayStyle/hidden categories after export.

## Stability & Reliability

- [CrashAnalyzer] Implement sentinel health file: create before export, delete on success; warn on next startup if file persists (previous crash detected).
- [CrashAnalyzer] Add `ExportResult.IsCritical` flag for failures that killed the process or left Revit in an unstable state.
- [CrashAnalyzer] Configure WER minidumps for `Revit.exe` via registry in `Application.OnStartup` (low priority, requires admin rights for dump reading).
- [PDF] Add fallback `ResetToDefaults` via shell command (`rundll32 printui.dll,PrintUIEntry`) if registry reset fails.
- [Spooler] Add WMI check for ghost print jobs (hanging in "Spooling") before `SubmitPrint`.
- [Spooler] Monitor print queue for jobs that exceed expected completion time.
- [IO] Add write-access check for `ExportDirectory` in `SheetProcessorBase.Execute`; warn if network path.
- [License] Test `OpenAndActivateDocument` with detached mode on unsaved central models (RVT with no detached-before-sync).
- [License] Test behavior under network license timeout (>30 min export).
- [Memory] Add `#if REVIT2023_OR_GREATER` guard for `FilteredElementCollector.Dispose()` on Revit versions that support it.

## Operations

- Exercise PDF, DWG, NWC, IFC, and DATA end to end in Revit 2019, 2023, and 2026 on representative projects.
- Add Windows Defender exclusion for `%TEMP%\RevitBIMFusion\` and `%USERPROFILE%\Documents\RevitBIMFusion\` via PowerShell script.
- Test network share export paths (NAS latency, permissions).
- Measure disk I/O with `PerformanceCounter` in debug mode to validate `VerifyFileWithRetry` timeout limits.
