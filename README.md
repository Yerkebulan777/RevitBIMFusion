# RevitBIMFusion

Revit add-in for Revit 2019–2026. It exports drawings, exchanges tasks with WorkerBridge, and creates automatic dimensions.

| Revit | TFM            | Config      |
| ----- | -------------- | ----------- |
| 2019  | net47          | `Debug.R19` |
| 2023  | net48          | `Debug.R23` |
| 2024  | net48          | `Debug.R24` |
| 2025  | net8.0-windows | `Debug.R25` |
| 2026  | net8.0-windows | `Debug.R26` |

Build for Revit 2023 with `dotnet build -c Debug.R23`. A host build in `Release.Rxx` automatically creates an MSI for that Revit year, for example `dotnet build RevitBIMFusion.sln -c Release.R23`. Find it in `Output/ru-RU/`. Disable MSI creation with `-p:BuildMsi=false`; CI builds Debug configurations and does not produce MSI packages. Signing and release instructions are in [Contributing](CONTRIBUTING.md#release-versioning--process).

F5 and the MSI install add-ins to `%APPDATA%\Autodesk\Revit\Addins\<year>\` (one package per Revit year). Uninstall removes those files and any legacy `%ProgramData%` `.addin`. Cleaning the host project also removes its add-in copy.

AutoDIM settings are stored in `Documents/RevitBIMFusion/Settings/AutoDimensionAlgorithm.xml`, outside the add-in installation folder. Save valid H/V dimension types through AUTODIM → Settings before the first headless run. See [AutoDimension settings](Docs/AutoDimension.md#настройки-алгоритма-settings).

[Architecture](Docs/Architecture.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Contract](Docs/BimPluginContract.md) · [Export](Docs/Export.md) · [AutoDimension](Docs/AutoDimension.md) · [Style](STYLEGUIDE.md) · [License](LICENSE.txt)
