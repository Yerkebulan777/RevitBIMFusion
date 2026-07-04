# Backlog

Only unresolved work belongs here. Completed implementation history is available in Git.

## Correctness

- Align printed sheet bounds with the title block on representative Revit projects.
- Validate NWC geometry, coordinates, links, and parameters against known-good Navisworks output.

## Contract

- Decide whether the task filename needs a separate attempt token in addition to `commandId`.
- Decide whether DWG freshness can be proven from contract metadata; until then, do not infer completeness from an arbitrary subset of `.dwg` files.

## Operations

- Exercise PDF, DWG, NWC, IFC, and DATA end to end in Revit 2019, 2023, and 2026 on representative projects.
