# RevitBIMFusion — User Guide

**RevitBIMFusion** is an Autodesk Revit add-in for Revit 2019-2026. It automates sheet export to PDF, DWG, and NWC, and also supports Worker mode for external automation.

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
4. Start Revit. The **BIM Fusion** ribbon tab appears with export and Worker buttons.

`{RevitVersion}` is the Revit version:
- Revit 2019 → `2019`
- Revit 2023 → `2023`
- Revit 2024 → `2024`
- Revit 2025 → `2025`
- Revit 2026 → `2026`

---

## Usage

After installation, Revit shows the **BIM Fusion** ribbon tab:

| Button | Format | Action |
|--------|--------|--------|
| **PDF** | `.pdf` | Prints all sheets through an installed virtual PDF printer and merges them into one PDF with bookmarks by sheet number |
| **DWG** | `.dwg` | Exports each sheet to a separate DWG file |
| **NWC** | `.nwc` | Exports a 3D view to Navisworks NWC |
| **Worker** | JSON | Executes a task from `TaskFile` for an external orchestrator |

### Export Flow

1. Open a project in Revit.
2. Click one of the three export buttons on the **BIM Fusion** tab.
3. Wait for completion. Files are written to the `Export` folder next to the Revit project:

```
YourProject/
├── YourProject.rvt
└── Export/
    ├── 02_DWG/        # DWG files, one per sheet
    ├── 03_PDF/        # Single PDF file with all sheets
    └── 05_NWC/        # NWC file from the 3D view
```

### PDF Notes

- **A supported virtual PDF printer is required.** The add-in currently detects PDF24 and PDFCreator through `VirtualPrinterQueue`; if neither is installed, the PDF button is unavailable.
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

RevitBIMFusion supports **BIM Worker** mode: an external orchestrator starts Revit and sends export commands through JSON files.

In this mode:
- Revit starts with Worker task CLI arguments.
- Commands arrive through `TaskFile` JSON.
- Results are written to `ResultFile` JSON.
- Logs are written to `WorkerBridge.log`.
- The executor is selected through `RevitBIMFusion/appsettings.json`: `Production` for real export, `Mock` for bridge-scenario debugging.

This mode is **not required** for normal ribbon-button usage.

---

## FAQ

### The Add-In Does Not Appear in Revit

1. Check that the files are in the correct folder. See [Installation](#installation).
2. Check the Revit version. The add-in build must match your Revit version.
3. Check the logs in `Documents\RevitBIMFusion\`.

### The PDF Button Is Unavailable or Export Reports That No Virtual PDF Printer Is Available

Install PDF24 or PDFCreator and restart Revit. The add-in detects installed supported printers automatically.

### How Many Sheets Can Be Exported?

There is no fixed limit. Exporting 500+ sheets can take several minutes. Progress is logged every 50 sheets.

### Can Export Be Cancelled?

Revit does not support cancelling external commands. Export runs until all sheets are processed or until the first error, depending on startup options.

---

## Support

For add-in questions, contact the developer through issues in the project repository.
