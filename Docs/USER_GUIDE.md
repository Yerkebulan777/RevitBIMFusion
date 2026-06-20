# RevitBIMFusion — User Guide

**RevitBIMFusion** is an Autodesk Revit add-in for Revit 2019-2026. It exposes a single **Worker** button; all exports (PDF, DWG, NWC) are driven by an external orchestrator through the `TaskFile`/`ResultFile` JSON contract. The add-in has no per-format buttons on the ribbon.

---

## Installation

### Requirements

| Program | Version |
|---------|---------|
| Autodesk Revit | 2019, 2023, 2024, 2025, or 2026 |
| Windows | 10 or 11, 64-bit |
| PDF virtual printer | PDF24 or PDFCreator |

### Install the Add-In

1. Download the latest build from releases.
2. Copy the files to one of these folders:
   - **Current user:** `%APPDATA%\Autodesk\Revit\Addins\{RevitVersion}\`
   - **All users:** `%PROGRAMDATA%\Autodesk\Revit\Addins\{RevitVersion}\`
3. Make sure the `.addin` file and `.dll` assemblies are in the same folder.
4. Start Revit. The **BIM Fusion** ribbon tab appears with a single **Worker** button.

`{RevitVersion}` is the Revit version:
- Revit 2019 → `2019`
- Revit 2023 → `2023`
- Revit 2024 → `2024`
- Revit 2025 → `2025`
- Revit 2026 → `2026`

---

## Usage

After installation, Revit shows the **BIM Fusion** ribbon tab with a single button:

| Button | Action |
|--------|--------|
| **Worker** | Executes a task from `TaskFile` for an external orchestrator (PDF, DWG, NWC are all available through the worker) |

There is no per-format button on the ribbon. All exports go through the WorkerBridge: the
external orchestrator starts Revit with a `TaskFile`, the add-in runs the export, and the
result is written back as a `ResultFile`. Manual debugging is also possible from the ribbon:
clicking **Worker** opens a file dialog to pick a `TaskFile` JSON.

### Worker Flow (Production)

1. The orchestrator (Telegram Bot, CI job, custom script) starts Revit with the
   `TaskFile` path as a CLI argument. Revit must be configured to load the add-in.
2. The add-in opens the requested `TaskFile.FilePath` with safe `OpenOptions`
   (audit, detach from central) and runs the export.
3. The result is written atomically to `TaskFile.ResultFilePath`. The orchestrator
   reads the `ResultFile` JSON for status, output paths, and error details.

### Worker Flow (Manual Debug)

1. Open a project in Revit.
2. Click the **Worker** button on the **BIM Fusion** tab.
3. Pick a `TaskFile` JSON. The add-in runs the export against the active document.
4. Files are written to the `Export` folder next to the Revit project:

```
YourProject/
├── YourProject.rvt
└── Export/
    ├── 02_DWG/        # DWG files, one per sheet
    ├── 03_PDF/        # Single PDF file with all sheets
    └── 05_NWC/        # NWC file from the 3D view
```

### PDF Notes

- **A supported virtual PDF printer is required.** The add-in currently detects PDF24 and PDFCreator through `VirtualPrinterQueue`; if neither is installed, the PDF task fails with an explicit error.
- All sheets are merged into **one PDF file** with bookmarks by sheet number/name.
- Sheets of any size are supported, including A4, A3, A2, A1, A0, and custom sizes.
- Mixed portrait/landscape sheets are printed in separate format groups so each group receives the correct Revit `PrintSetting`.
- Windows custom paper sizes are created through the local print spooler for the selected PDF driver. If Windows or the driver refuses a custom form, the affected format group is reported as an export error.

### Supported PDF Printers on Windows

| Printer | Status | Notes |
|---------|--------|-------|
| PDF24 | Supported | Uses the current user's PDF24 registry profile for automatic save. PDF24 v10+ stores settings under `HKCU\SOFTWARE\PDF24`. |
| PDFCreator | Supported | Uses PDFCreator automatic mode with predefined output directory/name and skipped print dialog. |
| Microsoft Print to PDF | Not supported | It is available in Windows 10/11, but it does not provide a stable app-level autosave profile for unattended Revit export. |

### DWG Notes

- Each sheet is exported to a **separate DWG file**.
- File names are generated from sheet names.
- DWG settings: AutoCAD 2007, millimeters, TrueColor.

### NWC Notes

- Exports a 3D view with Fine detail and ShadingWithEdges.
- Hides masses and lines.
- Uses shared coordinates.

---

## Logs

Add-in logs are saved to `Documents\RevitBIMFusion\`:

| File | Contents |
|------|----------|
| `RevitBIMFusion.log` | Main application logs |
| `ExportModule.log` | PDF/DWG/NWC export logs |
| `WorkerBridge.log` | BIM Worker logs, when Worker mode is used |

Logs are retained for **31 days**. Each file is capped at **10 MB**.

---

## Worker Mode for Automation

RevitBIMFusion is built around the **BIM Worker** mode: an external orchestrator starts
Revit and sends export commands through JSON files. The **Worker** ribbon button exists
to support manual debugging — the add-in has no other UI surface for export.

In this mode:
- Revit starts with Worker task CLI arguments.
- Commands arrive through `TaskFile` JSON.
- Results are written to `ResultFile` JSON.
- Logs are written to `WorkerBridge.log`.
- The executor is selected through `RevitBIMFusion/appsettings.json`: `Production` for real export, `Mock` for bridge-scenario debugging.

For the full JSON contract see [`BimPluginContract.md`](BimPluginContract.md).

---

## FAQ

### The Add-In Does Not Appear in Revit

1. Check that the files are in the correct folder. See [Installation](#installation).
2. Check the Revit version. The add-in build must match your Revit version.
3. Check the logs in `Documents\RevitBIMFusion\`.

### The PDF Task Fails With "No Virtual PDF Printer Available"

Install PDF24 or PDFCreator and restart Revit. The add-in detects installed supported printers automatically.

### How Many Sheets Can Be Exported?

There is no fixed limit. Exporting 500+ sheets can take several minutes. Progress is logged every 50 sheets.

### Can Export Be Cancelled?

Revit does not support cancelling external commands. Export runs until all sheets are processed or until the first error, depending on the `continueOnError` option in the `TaskFile.options` block.

---

## Support

For add-in questions, contact the developer through issues in the project repository.
