# TextLayoutEngine Split Implementation Plan

> **For agentic workers:** Inline execution in this session (user asked «реализуй»).

**Goal:** Split `DimensionTextLayoutExactEngine` into stage types under `Services/TextLayout/` with clear names; behavior unchanged.

**Architecture:** Thin `TextLayoutEngine` orchestrates `TextLayoutContext` + Classify / Fit / Terminals / Ladder / Collisions. Session, tests, docs updated to new names.

**Tech Stack:** C# net48/net8, xunit (net8), Revit XYZ stubs in tests.

## Global Constraints

- Behavior and thresholds unchanged; tests are the oracle.
- No DI/interfaces for stages — `internal sealed` + static `Apply` on context.
- Do not commit unless user asks (user rule).
- Folder `AutoDimensionModule/Services/TextLayout/`, namespace `AutoDimensionModule.Services`.

### Task 1: Models + Context + Collisions + stages + Engine

- Create files per design table; delete `DimensionTextLayoutExactEngine.cs`.
- Rename types per design; `DimensionTextChainKind` → `TextLayoutChainKind`.
- Keep `DimensionTextLayoutContext` (placement DTO) as-is except Kind type.

### Task 2: Callers + tests + csproj + docs

- Update Session, Placement, Positions, tests, csproj Compile Include, AGENTS.md, AutoDimension*.md.

### Task 3: Verify

- `dotnet test AutoDimensionModule.Tests`
