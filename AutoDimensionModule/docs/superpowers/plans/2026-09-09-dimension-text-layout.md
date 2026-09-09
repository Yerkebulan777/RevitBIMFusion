# Dimension text layout implementation plan

**Goal:** совместно размещать короткие размерные подписи с ограниченным временем поиска.

**Architecture:** чистые числовые кандидаты и геометрические конфликты; ограниченный поиск внутри пространственно связанных групп; пакетное применение через существующие Revit helpers.

**Tech stack:** C#, net47/net48/net8.0-windows, xUnit net8.0. Для конечных небольших наборов кандидатов используем стандартный branch-and-bound без новой нативной зависимости. Он решает ту же задачу выбора, допускает начальное решение и остановку по бюджету; измеряем практическую скорость, не заявляем превосходство над CP-SAT.

## Tasks

- [ ] Pure search: LabelLayoutModels.cs, LabelGeometry.cs, LabelGroupSolver.cs. Lexicographic objective, no partial assignment called feasible, time/node caps, exhaustive small-instance oracle tests.
- [ ] Candidate and batch layout: LabelCandidates.cs, LabelBatchLayout.cs, LabelSpatialIndex.cs. Ordered rows, 48 candidates maximum, mixed orientation groups, local search with fixed surroundings, safe unresolved registration.
- [ ] Revit integration: DimensionTextLayoutSession.cs and DimensionPlacement.cs. Collect before solving, per-text metrics, apply once, readback and actual-box validation, unresolved diagnostics. Preserve existing geometry and leader-enabling contract.
- [ ] Verification: tests for corners, reversed order, obstacles, dense groups, exhausted budgets; timed 100/1000/5000-label inputs; build Debug.R19, Debug.R23, Debug.R26 without deployment.
- [ ] Review and documentation: review final changes, record measured timings and native Revit limitations, update algorithm documentation.

## Progress and decisions

- User approved the design and performance requirement. Implementation branch: codex/dimension-text-layout.
- Ruling: use a bounded managed branch-and-bound solver for the finite candidate model, avoiding native-library deployment changes. Cost if insufficient: replace the solver with CP-SAT behind the same numeric input after measured evidence.
- Geometry of native Revit leaders and font bounds still requires visual validation in Revit; automated guarantees apply to conservative proxy geometry.
