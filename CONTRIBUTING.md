# Contributing

## Pull requests

- Branch from `master`. Build `Debug.R23` locally. CI builds `Debug.R19`, `Debug.R23` and `Debug.R26` with `-warnaserror`.
- Run `dotnet format --verify-no-changes` before you open a PR.
- A new module needs its own `AGENTS.md`.
- WorkerBridge changes: check [BimPluginContract.md](Docs/BimPluginContract.md) and the XSD schemas.
- User-visible changes: add an entry under `[Unreleased]` in [CHANGELOG.md](CHANGELOG.md). Update the module, architecture or contract docs when they change.
- New export format: implement `IExportProcessor`. `CommonUtils` must not reference the Revit API. Worker exports run through `TaskExecutor`.
- Follow [STYLEGUIDE.md](STYLEGUIDE.md) for code.

## Checks before commit

You need Node.js 22.22.1 or newer, npm, the .NET SDK 10, the .NET Framework 4.7 and 4.8 targeting packs, and Git LFS (Revit families `*.rfa` are stored in LFS). From the repository root:

```powershell
npm ci
```

`prepare` installs Husky. The pre-commit hook runs:

1. `npx lint-staged`: Prettier formats staged files of supported types. C# is skipped.
2. `npm run typecheck`: builds the solution in `Debug.R23` with `-warnaserror`. It does not launch or deploy Revit.

`npm test` runs the same tests locally. CI runs them on every configuration. Any hook failure blocks the commit.

Before you commit, check that the change adds no code that can be removed, no unneeded complexity, no slowdown on large models, and no new dependency.

### AutoDIM regression (agent / headless)

- Pure logic: `npm test` (runs all four `*.Tests` projects).
- Full run on a model: deploy the host (`Debug.R23`), then run `scripts/run-autodim.ps1` ([contract](Docs/BimPluginContract.md#autodim), skill [run-autodim](.agents/skills/run-autodim/SKILL.md)).
- Runner protocol without Revit: `scripts/test-run-autodim.ps1`.
- A package passes when every view reports `IsComplete` (full Apply, dimensions, visibility, text read). The `U`/`C` metrics in `report.md` are not enough on their own.

## Pre-release review

Run this before a release or a large refactor.

- Check the rules in [STYLEGUIDE.md](STYLEGUIDE.md). Start with the scan below.
- WorkerBridge writes a `ResultFile` on expected errors. Otherwise the orchestrator times out.
- A `CannotExport` failure must be diagnosable from the log.

```powershell
rg "Thread\.Sleep|SpinWait|Debug\.Fail|Debug\.WriteLine|catch\s*\{\s*\}" -g "*.cs"
rg "File\.Move|Context\.UiApplication|NET5_0_OR_GREATER|REVIT20" -g "*.cs"
```

## CI Runner

`build.yml` runs on the cloud `windows-2022` image by default. To run CI on your own machine:

1. Install the .NET SDK 10, the .NET Framework 4.7 and 4.8 Developer Packs (targeting packs for R19, R23 and R24), Git with Git LFS, and PowerShell 7 (`pwsh`).
2. In GitHub, go to Settings → Actions → Runners → **New self-hosted runner** (Windows x64). Run the commands shown. Use `.\config.cmd` with `--runasservice` so the runner works without a signed-in user.
3. In GitHub, go to Settings → Secrets and variables → Actions → **Variables**. Set `CI_RUNNER` to `["self-hosted","windows"]`.

To go back to the cloud runner, delete `CI_RUNNER`. On one runner, the R19/R23/R26 matrix runs one job after another. The runner executes code from pull requests, so do not enable it for a public repository or for PRs from forks.

`.github/workflows/release.yml` uses the same `CI_RUNNER` variable (falling back to `["self-hosted","windows"]`) and signs the MSI packages with the GitHub Actions secrets `SIGN_PFX_BASE64` and `SIGN_PFX_PASSWORD`.

## Release Versioning & Process

The version is SemVer 2.0.0. `major.minor` and the suffix come from [Directory.Version.props](Directory.Version.props) (`VersionPrefix`, `VersionSuffix`). In an MSI build, `Z` is the git commit count, so it needs the full history; other builds keep `0` from the file.

Every non-doc push to `master` (or a manual run of **Release MSI**) automatically builds all 5 signed MSIs on the self-hosted runner and updates the rolling `latest` GitHub Release (MSI files only, empty description). Manual release steps:

1. For a new major or minor version, update `Directory.Version.props`.
2. Rename `[Unreleased]` in `CHANGELOG.md` to `## [X.Y.Z] - YYYY-MM-DD`. `Z` is `git rev-list --count HEAD` plus 1 (the release commit).
3. Run the tests and builds:
   ```powershell
   npm test
   dotnet build RevitBIMFusion.sln -c "Debug.R19"
   dotnet build RevitBIMFusion.sln -c "Debug.R23"
   dotnet build RevitBIMFusion.sln -c "Debug.R26"
   ```
4. Commit, so the MSI gets the release number:
   ```powershell
   git commit -am "chore(release): vX.Y.Z"
   ```
5. Build a signed MSI for each Revit year. See [Installer/AGENTS.md](Installer/AGENTS.md).
   ```powershell
   foreach ($c in 'Release.R19','Release.R23','Release.R24','Release.R25','Release.R26') {
     dotnet build RevitBIMFusion.sln -c $c -p:SignThumbprint=<thumbprint>
   }
   ```
6. Tag and push:
   ```powershell
   git tag -a vX.Y.Z -m "Release vX.Y.Z"
   git push origin master --tags
   ```
