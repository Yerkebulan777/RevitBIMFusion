# AGENTS.md

Extends [`CLAUDE.md`](CLAUDE.md) for WARP (warp.dev). Full guidance in CLAUDE.md. Read first.
Code conventions: [`CODESTYLEGUIDE.md`](CODESTYLEGUIDE.md).

## Module AGENTS.md

Per-module guides in [`CLAUDE.md → Module-Specific Documentation`](CLAUDE.md#module-specific-documentation). No duplicate table here — update one place.

## Запрет отката реализованного

Не откатывай/не упрощай до старой версии по своей инициативе. Исключение: критическая ошибка — чинить, откат только после подтверждения пользователем.

Изменение реализованного кода допускается при наличии логичного обоснования (обоснованной причине для отката или упрощения): в этом случае сначала объясни причины и согласуй с пользователем.

## Single C# Syntax for All TFM (PolySharp)

One codebase for net47/net48/net8.0 — no `#if` for language features. PolySharp 1.15.0 polyfills `System.Index`, `System.Range`, records, `init`, nullable annotations on net4x. See [`CLAUDE.md → PolySharp`](CLAUDE.md#polysharp--single-c-syntax-for-all-tfm).

**Never downgrade modern syntax to fix build errors.** If `CS0518`/`CS0656` (`System.Index`/`System.Range` not defined) appears on net4x, the fix is in `Directory.Build.targets`: ensure `PolySharpExcludeGeneratedTypes` does not list `System.Index`/`System.Range` — do NOT rewrite `arr[^1]` → `arr[arr.Count - 1]` or `s[a..]` → `s.Substring(a)`.

## Slash Commands

| Command | Description |
|---------|-------------|
| [`/build-all-revit`](.kilo/command/build-all-revit.md) | Run `dotnet format` and sequentially build `Debug.R19` → `Debug.R23` → `Debug.R26` with a conservative auto-fix loop for compile errors. Code **must** remain compatible with all three target frameworks (`net47`, `net48`, `net8.0-windows7.0`); `PolySharp` 1.15.0 polyfills are auto-injected on `net4x` only. |

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (1267 symbols, 2599 relationships, 103 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows. For regression review, compare against the default branch: `detect_changes({scope: "compare", base_ref: "master"})`.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- When exploring unfamiliar code, use `query({search_query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `context({name: "symbolName"})`.
- For security review, `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).

## Never Do

- NEVER edit a function, class, or method without first running `impact` on it.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis.
- NEVER rename symbols with find-and-replace — use `rename` which understands the call graph.
- NEVER commit changes without running `detect_changes()` to check affected scope.

## Resources

| Resource | Use for |
|----------|---------|
| `gitnexus://repo/RevitBIMFusion/context` | Codebase overview, check index freshness |
| `gitnexus://repo/RevitBIMFusion/clusters` | All functional areas |
| `gitnexus://repo/RevitBIMFusion/processes` | All execution flows |
| `gitnexus://repo/RevitBIMFusion/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
|------|---------------------|
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->
