# RevitBIMFusion

Revit add-in (2019–2026): export, WorkerBridge, auto-dimension. Explicit composition, structured logging.

## Features

- Multi-version: Revit 2019–2026 (net47 / net48 / net8.0-windows)
- Export PDF, DWG, NWC, IFC, DATA via `TaskFile`/`ResultFile` XML
- Parallel PDF: `PDF24`, `PDF24-N`, optional `PDFCreator`
- Auto-dimension on Floor Plan (ribbon)
- WorkerBridge integration with external orchestrator

## Architecture

```
RevitBIMFusion/           Host
CommonUtils/              Logging, files
GeometryUtils/            Planar 2D geometry (XYZ / Revit API)
RevitUtils/               Revit helpers
DrawingExportModule/      Export (PDF, DWG, NWC, IFC, DATA)
WorkerBridge/             XML contract
AutoDimensionModule/      Auto-dimension
ProjectParametersExportModule/  Shared-parameters FOP export
VerticalReinforcementModule/    Wall reinforcement
```

Details: [`Docs/Architecture.md`](Docs/Architecture.md)

## Quick Start

```powershell
dotnet build -c "Debug.R23"
```

Build rules: [`CONTRIBUTING.md`](CONTRIBUTING.md), [`STYLEGUIDE.md`](STYLEGUIDE.md), [`CLAUDE.md`](CLAUDE.md)

## Documentation

| Doc | Contents |
|-----|----------|
| [`STYLEGUIDE.md`](STYLEGUIDE.md) | C# coding conventions (mandatory for AI and contributors) |
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | Dev rules, PR |
| [`Docs/Architecture.md`](Docs/Architecture.md) | Structure, commands |
| [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) | Worker XML contract |
| [`Docs/Export.md`](Docs/Export.md) | Export algorithm — контракт: конвейер, пути, именование листов, инварианты |
| [`Docs/AutoDimension.md`](Docs/AutoDimension.md) | Auto-dimension: overview + создание размера + links to perimeter & rooms algorithms |
| [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md) | Perimeter: flood-fill, contour, Room Bounding |
| [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md) | Rooms: IFC contour, offset, merge, filter, draw |
| [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md) | Раскладка текста: зачем, стадии Exact, XML |
| [`CONTEXT.md`](CONTEXT.md) | Domain vocabulary |
| Module `AGENTS.md` | Per-module AI guides — see [`CLAUDE.md`](CLAUDE.md) |

## Versions

| Revit | TFM | Config |
|-------|-----|--------|
| 2019 | net47 | R19 |
| 2023–2024 | net48 | R23/R24 |
| 2025–2026 | net8.0-windows | R25/R26 |

MIT — [`LICENSE.txt`](LICENSE.txt)
