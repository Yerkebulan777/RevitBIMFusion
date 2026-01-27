# ExportModule Algorithm

## Command flow
- Validate active document and that it is saved; otherwise cancel.
- Build ExportRequest from document metadata and settings.
- Show export configuration dialog; if cancelled, return.
- For each selected format (PDF/DWG/NWC), run ExportCoordinator -> processor.
- Summarize results, show dialog, optionally open output folder.
- On exception, copy details to clipboard and return failed.
