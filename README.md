# RevitBIMFusion

Revit add-in for Revit 2019–2026. On Revit 2019 it provides the Export commands only; on Revit 2023 and newer it also builds automatic dimensions (AutoDIM), validates families, and reviews Navisworks clashes (ClashWorks).

- **Build:** `dotnet build -c Debug.R23`; other Revit years and deployment are in [AGENTS.md](AGENTS.md#build).
- **Install:** one MSI per Revit year, see [Installer](Installer/AGENTS.md). The add-in goes to `%APPDATA%\Autodesk\Revit\Addins\<year>\`.
- **Release:** [Contributing](CONTRIBUTING.md#release-versioning--process).

[Architecture](Docs/Architecture.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Contract](Docs/BimPluginContract.md) · [Export](Docs/Export.md) · [AutoDimension](Docs/AutoDimension.md) · [ClashWorks](Docs/ClashWorks.md) · [Style](STYLEGUIDE.md) · [License](LICENSE.txt)
