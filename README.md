# RevitBIMFusion

RevitBIMFusion is an Autodesk Revit add-in for BIM automation and design tooling. It supports Revit 2019-2026 and uses a modular architecture with dependency injection and structured logging.

## Features

- **Multi-version support:** works with Revit 2019-2026.
- **Modern architecture:** DI through `Microsoft.Extensions.DependencyInjection`, hosting through `Microsoft.Extensions.Hosting`.
- **Structured logging:** Serilog with `Microsoft.Extensions.Logging` integration.
- **Modular structure:** extensible feature-module system.
- **Three separate export buttons:** PDF / DWG / NWC on the ribbon.
- **WorkerBridge:** integration with an external BIM Worker orchestrator (Telegram Bot) through a JSON contract.
- **Cross-target support:** .NET Framework 4.7/4.8 and .NET 8.0-windows.

## Architecture

```
RevitBIMFusion.sln
├── RevitBIMFusion/      (Host)   — entry point, DI root, ribbon
├── CommonUtils/         (Infra)  — hosting and shared utilities
├── RevitUtils/          (Infra)  — Revit API helpers (frozen zone)
├── ExportModule/        (Module) — PDF/DWG/NWC export
└── WorkerBridge/        (Bridge) — bridge to the external BIM Worker
```

> The detailed architecture diagram, startup flows, and command pattern are documented in [`Docs/Architecture.md`](Docs/Architecture.md).

## Technologies

| Library | Purpose |
|---------|---------|
| `Microsoft.Extensions.Hosting` | DI and hosting |
| `Serilog` + `Serilog.Extensions.Logging` | Logging |
| `Nice3point.Revit.Toolkit` | Revit API integration |
| `System.Text.Json` | JSON for WorkerBridge |

## Quick Start

```powershell
dotnet build -c "Debug.R25"
```

> Build commands, coding rules, and CI/CD guidance are in [`CONTRIBUTING.md`](CONTRIBUTING.md).

## Documentation

| File | Contents |
|------|----------|
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | Development rules, build, PR process, coding standards |
| [`Docs/Architecture.md`](Docs/Architecture.md) | Solution architecture, startup flow, command pattern |
| [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) | `TaskFile`/`ResultFile` JSON contract for WorkerBridge |
| [`Docs/TaskFile.schema.json`](Docs/TaskFile.schema.json), [`Docs/ResultFile.schema.json`](Docs/ResultFile.schema.json) | JSON Schema for the WorkerBridge contract |
| [`Docs/Performance.md`](Docs/Performance.md) | Performance patterns |
| [`Docs/Recommendations.md`](Docs/Recommendations.md) | Strategic recommendations, risks, best practices |
| [`Docs/USER_GUIDE.md`](Docs/USER_GUIDE.md) | User guide |

### Module AGENTS.md for AI Agents

| Module | AGENTS.md |
|--------|-----------|
| RevitBIMFusion (host) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) |

## Version Support

| Revit | Target Framework | Configuration | Status |
|-------|------------------|---------------|--------|
| 2019  | .NET Framework 4.7 | R19 | Supported |
| 2023  | .NET Framework 4.8 | R23 | Supported |
| 2024  | .NET Framework 4.8 | R24 | Supported |
| 2025  | .NET 8.0-windows | R25 | Supported |
| 2026  | .NET 8.0-windows | R26 | Supported |

## License

The project is distributed under the MIT license. See [`LICENSE.txt`](LICENSE.txt) for details.
