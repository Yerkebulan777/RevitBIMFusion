# VerticalReinforcementModule — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Новый модуль для вертикального армирования стен. Пока это каркас под будущую логику создания и проверки арматурных рядов, привязки к стенам и генерации параметров/маркировки.

## Intended flow

`VerticalReinforcementCoordinator` → `WallReinforcementService` → `ReinforcementLayout` / `ReinforcementSegment` → model validation → Revit placement/output.

## Structure

| Path | Role |
|------|------|
| `Core/VerticalReinforcementCoordinator.cs` | orchestrator; bootstrap and validation entry |
| `Models/VerticalReinforcementModels.cs` | request/segment geometry models |
| `Services/WallReinforcementService.cs` | wall selection, filtering and layout planning |

## Rules

- Keep Revit API work inside `RevitUtils` helpers where possible.
- Use `GeometryUtils` for wall and segment math; avoid Revit geometry in business logic.
- A public API must be documented with a short, explicit comment in Russian when behaviour is non-obvious.

## Add feature

1. Add a service under `Services/`.
2. Add a request/DTO in `Models/`.
3. Hook the coordinator from the host application when the command is ready.
4. Update `README.md`, `CLAUDE.md`, and `Docs/Architecture.md` if the module becomes visible to users or adds a ribbon command.
