# RevitBIMFusion

RevitBIMFusion is an Autodesk Revit add-in for BIM automation and design tooling. It supports Revit 2019-2026 and uses explicit host composition with structured logging.

## Features

- **Multi-version support:** works with Revit 2019-2026.
- **Explicit composition:** host-owned `AppServices` wires services, command handlers, and WorkerBridge executors.
- **Structured logging:** `Microsoft.Extensions.Logging` surface backed by the in-house `CommonUtils.Logging` file logger.
- **Modular structure:** extensible feature-module system.
- **Single ribbon button** (`Worker`) — the only entry point. All exports (PDF, DWG, NWC) are driven by an external orchestrator through the `TaskFile`/`ResultFile` JSON contract.
- **WorkerBridge:** integration with an external BIM Worker orchestrator (Telegram Bot) through a JSON contract.
- **Cross-target support:** .NET Framework 4.7/4.8 and .NET 8.0-windows.

## Architecture

```
RevitBIMFusion.sln
├── RevitBIMFusion/      (Host)   — entry point, AppServices composition root, ribbon
├── CommonUtils/         (Infra)  — logging and shared utilities
├── RevitUtils/          (Infra)  — Revit API helpers (frozen zone)
├── ExportModule/        (Module) — PDF/DWG/NWC export
└── WorkerBridge/        (Bridge) — bridge to the external BIM Worker
```

> The detailed architecture diagram, startup flows, and command pattern are documented in [`Docs/Architecture.md`](Docs/Architecture.md).

## Technologies

| Library | Purpose |
|---------|---------|
| `AppServices` / `HandlerRegistry` | Host composition and command handler resolution |
| `CommonUtils.Logging` + `Microsoft.Extensions.Logging.Abstractions` | Logging |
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
| [`Docs/CommandExecutionAlgorithm.md`](Docs/CommandExecutionAlgorithm.md) | Step-by-step trace of one command execution, from Revit startup to `ResultFile` |
| [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) | `TaskFile`/`ResultFile` JSON contract for WorkerBridge |
| [`Docs/TaskFile.schema.json`](Docs/TaskFile.schema.json), [`Docs/ResultFile.schema.json`](Docs/ResultFile.schema.json) | JSON Schema for the WorkerBridge contract |
| [`Docs/Performance.md`](Docs/Performance.md) | Performance patterns & guidelines |
| [`Docs/Recommendations.md`](Docs/Recommendations.md) | Strategic recommendations, risks, best practices |
| [`Docs/ExportDirectoryDuplication.md`](Docs/ExportDirectoryDuplication.md) | Analysis of export directory logic duplication |
| [`Docs/USER_GUIDE.md`](Docs/USER_GUIDE.md) | End-user installation & usage guide |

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
