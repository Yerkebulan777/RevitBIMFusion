---
description: Run dotnet format + sequential build for Revit R19/R23/R26, auto-fix compiler errors with bounded retries, report diff.
agent: build
---

# Build All Revit — Format + Sequential Build for R19 / R23 / R26

## What This Command Does

Run `dotnet format` over the whole solution, then sequentially build the three key Revit configurations and auto-fix compilation errors with a bounded, conservative repair loop. Final output is a structured report: which TFM failed, which files were changed, and what still needs human attention.

## Critical Context — Read First

The project is a **Revit add-in** that must compile on **three target frameworks simultaneously**. This is non-negotiable and is documented in `CLAUDE.md` (Cross-Platform Compatibility) and `CONTRIBUTING.md` (PR Review Checklist, item 1).

| Config | Revit | TFM | `REVIT20xx` define | Notes |
|---|---|---|---|---|
| `Debug.R19` / `Release.R19` | Revit 2019 | `net47` | `REVIT2019` | PolySharp polyfills required |
| `Debug.R23` / `Release.R23` | Revit 2023 | `net48` | `REVIT2023` | PolySharp polyfills required |
| `Debug.R26` / `Release.R26` | Revit 2026 | `net8.0-windows7.0` | `REVIT2026` | PolySharp NOT needed (BCL has it) |

> **PolySharp is auto-injected for `net4x` TFMs** by `Directory.Build.targets` (lines 4–14). It is already centralized at version `1.15.0` in `Directory.Packages.props` (line 45) and is **excluded from `net8.0-windows7.0`** — do not add it to net8.0 projects.
>
> When writing or fixing code, use `#if NET5_0_OR_GREATER` (true for net8.0) or `#if !NET5_0_OR_GREATER` (true for net47/net48) **only** when the API genuinely differs. Prefer platform-agnostic code.

The three TFM map to all used .NET runtimes: `net47` (R19), `net48` (R23), `net8.0-windows7.0` (R26). Skipping any blocks the PR per `CONTRIBUTING.md` rule 1.

## Inputs

| Name | Required | Default | Description |
|---|---|---|---|
| `config` | no | `Debug` | `Debug` or `Release` — applied to all three configurations (e.g. `Debug.R19`). |
| `fix` | no | `true` | If `true`, run conservative auto-fix on compile errors. If `false`, stop at first error. |
| `max_rounds` | no | `3` | Maximum auto-fix rounds per TFM before giving up. |
| `tfms` | no | `R19,R23,R26` | Comma-separated subset to build. Order is preserved. |

If the user passes no flags: format + sequential `Debug` build for R19 → R23 → R26, with up to 3 auto-fix rounds each.

## Procedure

### Step 0 — Pre-flight (skip with `--no-preflight`)

Verify the environment before running anything. If any check fails, stop and report.

```powershell
# 1. dotnet SDK available
dotnet --version

# 2. We are at the solution root
Test-Path -LiteralPath "RevitBIMFusion.sln"

# 3. All five configs are defined in <Configurations> (Directory.Build.props).
#    Check each token separately — they are not adjacent (R24/R25 sit between R23 and R26).
foreach ($tfm in 'Debug.R19','Debug.R23','Debug.R26') {
  Select-String -Path "Directory.Build.props" -Pattern ([regex]::Escape($tfm)) | Out-Null
}

# 4. PolySharp is centralized somewhere in Directory.Packages.props (line number is not fixed)
Select-String -Path "Directory.Packages.props" -Pattern 'PolySharp'

# 5. Auto-injection for net4x (Directory.Build.targets)
Select-String -Path "Directory.Build.targets" -Pattern 'PolySharp'
```

If a pre-flight check fails, **do not** try to silently fix it. Report the exact missing piece and stop.

### Step 1 — Restore once, then `dotnet format`

`CONTRIBUTING.md` PR rule: *"`dotnet format --verify-no-changes` passes"*. We restore the solution once up front (format needs `project.assets.json` to load the workspace — without it `dotnet format` exits 0 but silently formats nothing), then run format with `--no-restore`.

```powershell
# 1a. Restore the solution (format needs project.assets.json to load the workspace)
dotnet restore RevitBIMFusion.sln

# 1b. Apply formatting across the solution
dotnet format RevitBIMFusion.sln --no-restore --verbosity normal

# 1c. Verify no remaining drift
dotnet format RevitBIMFusion.sln --verify-no-changes --no-restore --verbosity quiet
```

Rules in `.editorconfig` are authoritative (`max_line_length = 160`, file-scoped namespaces, primary constructors, `_camelCase` private fields, `I`-prefixed interfaces, etc.). Do not loosen them to make format pass.

If the verify step at the end of the whole command still fails, **do not** rewrite the editorconfig to silence it.

### Step 2 — Sequential build, in fixed order

Build order is **R19 → R23 → R26**. This order matches `CONTRIBUTING.md` rule 2 and surfaces legacy-TFM errors (R19, net47) before the modern ones (R26, net8.0) — if you fix a polyfill issue, you fix it once for the worst TFM first.

```powershell
$tfms = if ($env:BUILD_TFMS) { $env:BUILD_TFMS -split ',' } else { 'R19','R23','R26' }
$cfg  = if ($env:BUILD_CONFIG) { $env:BUILD_CONFIG } else { 'Debug' }

foreach ($revit in $tfms) {
  $configuration = "$cfg.R$revit"
  Write-Host "=== Building $configuration ===" -ForegroundColor Cyan
  # Restore THIS config first — per-config TFM means each <Configuration>
  # resolves to a different <TargetFramework> (R19→net47, R23→net48,
  # R26→net8.0-windows7.0), and project.assets.json is overwritten on each
  # restore. Omitting this gives NETSDK1004/NETSDK1005 on a clean repo.
  dotnet restore "RevitBIMFusion.sln" --property:Configuration=$configuration
  dotnet build "RevitBIMFusion.sln" `
    --configuration $configuration `
    --no-restore `
    --verbosity minimal `
    /clp:NoSummary;ForceConsoleColor
  if ($LASTEXITCODE -ne 0) {
    Write-Host "BUILD FAILED: $configuration (exit $LASTEXITCODE)" -ForegroundColor Red
    # Move to Step 3 with the failing TFM, then return here on success.
  }
}
```

Why per-config restore: NuGet restore uses central package management with `RestorePackagesWithLockFile=true`, and each `<Configuration>` resolves to a different `<TargetFramework>`. `project.assets.json` is written to `obj/` once per restore and is overwritten, so a single restore cannot cover all three TFMs. The per-config restore above is the cheapest correct fix (~0.1s each, measured).

### Step 3 — Auto-fix loop (conservative, bounded)

This is the only step that touches source files. **It is intentionally narrow.** Anything outside this whitelist is a human task.

**Whitelist (safe to auto-apply):**

| Pattern | Fix |
|---|---|
| `CS0246: The type or namespace name 'X' could not be found` | Add `using` from the same project's other files. If no clear candidate, **report and skip**. |
| `CS0103: The name 'X' does not exist in the current context` | Same as CS0246 — look for a local declaration or `using`. |
| `CS0535: 'X' does not implement interface member 'Y'` | Implement the missing member as `throw new NotImplementedException("TODO: Y");` with a `#pragma warning disable CS0168` if needed, and add a `// TODO(build-all-revit): implement Y` comment. |
| `CS073X, CS054X` (signature mismatch / override issues) | If the new required member is `void M()` and the existing one is `void M(int x)`, **rename the existing one to `M(int x)` and add a new `M()` that calls the old one** if trivially derivable. Otherwise report. |
| `CS0029: Cannot implicitly convert type 'X' to 'Y'` for known-polyfilled types | Add explicit cast or `!` null-forgiving. Do not change semantics. |
| `CS8600-CS8604` nullable warnings turned errors | Add `?` or `!` minimally. Never `as any` / `@ts-ignore`-style. |
| Missing `partial` on a class that has a generated companion | Add `partial`. |
| `CS0246` for a type from a NuGet that is referenced in `Directory.Packages.props` but the project missed the `<PackageReference>` | Add the missing `<PackageReference Include="X" />` to the failing `.csproj`. |
| Missing `using static` for an extension method that now lives in a polyfilled namespace (net4x + PolySharp) | Add the using. |

**Forbidden auto-fixes (must report and stop):**

- Changing a public API signature (method rename, parameter reorder) without explicit user approval.
- Wrapping a failing class in `#if NET5_0_OR_GREATER` to silence it on net4x — that is a real bug.
- Adding empty `catch { }` to silence a CS016X warning.
- Changing `Directory.Build.props` TFMs or `Directory.Packages.props` versions.
- Removing or weakening `.editorconfig` rules.
- Suppressing a warning with `#pragma warning disable` **without** a `// WHY:` comment on the same line.
- Touching `RevitUtils/` (frozen zone per `RevitUtils/AGENTS.md`).
- Deleting or renaming a file.

**Loop contract:**

```
round = 0
while (build_failed and round < max_rounds):
    capture error set E
    for each error e in E:
        if e matches whitelist:
            apply minimal fix
        else:
            add e to "needs human" list and skip
    re-run dotnet build for the failing TFM only
    round += 1

if still failing:
    emit "BUILD FAILED after max_rounds" with:
        - failing TFM
        - remaining errors
        - list of files changed in this run
```

**Important:** the loop is **per TFM**, not global. Fix R19 errors with R19 as the active configuration. Do not switch configurations mid-loop. Different TFMs expose different polyfill shapes, and a fix that works on net8.0 may not work on net47.

### Step 4 — Report

Emit a single structured summary at the end, in this exact shape:

```text
=== build-all-revit summary ===
Config:       Debug (R19, R23, R26)
Format:       OK | FAILED (N files drifted)
R19 (net47):  OK | FAILED (N errors)
R23 (net48):  OK | FAILED (N errors)
R26 (net8.0): OK | FAILED (N errors)
Auto-fix:     N rounds, M files changed
Files changed:
  - path/to/File1.cs   (added using Revit.Something;)
  - path/to/File2.cs   (implemented IBar.M())
Needs human:
  - path/to/File3.cs:42  CS0161 'Foo.Bar' must return a value
  - ...
Next step:    git diff --stat  |  dotnet test
```

If everything is green, the "Needs human" section is empty and the report is the final answer. If anything failed, do **not** claim success — emit the failing TFM and the remaining errors verbatim.

## Cross-References

- `CLAUDE.md` → "Build Commands" and "Cross-Platform Compatibility" (mandatory three-platform build).
- `CONTRIBUTING.md` → "PR Review Checklist" item 1 and item 2 (build + format).
- `Directory.Build.props` → TFM ↔ Revit version mapping (lines 32–60).
- `Directory.Build.targets` → PolySharp auto-injection for `net4x` (lines 4–14).
- `Directory.Packages.props` → Centralized package versions, PolySharp 1.15.0 (line 45).
- `.editorconfig` → Formatting rules (max 160 cols, file-scoped namespaces, primary constructors, `_camelCase` fields).
- `RevitUtils/AGENTS.md` → "Do Not Delete Existing Files" — RevitUtils is a frozen zone.

## What This Command Does NOT Do

- Does not run tests. Use `dotnet test` after this command if you want test feedback.
- Does not commit. Per global rule, never commit without explicit user request.
- Does not push or open a PR.
- Does not modify `git config`, hooks, or CI files.
- Does not touch the `master` branch's `.gitnexus/` index — run `node .gitnexus/run.cjs analyze` separately if you need a re-index.
- Does not invoke Revit. Building produces deployable artifacts; the add-in is launched separately by Visual Studio (`F5`) or by loading the `.addin` manifest.
