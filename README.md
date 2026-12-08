# RevitBIMFusion

Revit add-in for Revit 2019–2026. On Revit 2019 it provides the Export commands only; on Revit 2023 and newer it also builds automatic dimensions (AutoDIM), validates families, and reviews Navisworks clashes (ClashWorks).

Build for Revit 2023 with `dotnet build -c Debug.R23`. Each Revit year has its own `Debug.Rxx` and `Release.Rxx` configuration (see [AGENTS.md](AGENTS.md#build)). On Windows, `dotnet build RevitBIMFusion.sln -c Release.R23` also creates the MSI for that year in `Output/ru-RU/` using the WixSharp installer from Nice3point RevitTemplates. Disable MSI creation with `-p:BuildMsi=false`. Signing and release steps are in [Contributing](CONTRIBUTING.md#release-versioning--process).

F5 and the MSI both install the add-in to `%APPDATA%\Autodesk\Revit\Addins\<year>\`, one package per Revit year. Uninstall removes those files and any legacy `%ProgramData%` `.addin`. Cleaning the host project also removes its add-in copy.

AutoDIM settings are stored in `Documents/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml`, outside the add-in folder. Edit them under **Размеры → Настройки**. See [AutoDimension settings](Docs/AutoDimension.md#настройки-алгоритма-settings).

[Architecture](Docs/Architecture.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Contract](Docs/BimPluginContract.md) · [Export](Docs/Export.md) · [AutoDimension](Docs/AutoDimension.md) · [Style](STYLEGUIDE.md) · [License](LICENSE.txt)
