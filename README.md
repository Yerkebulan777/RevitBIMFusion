# RevitBIMFusion

Revit add-in (2019–2026): export, WorkerBridge, auto-dimension.

| Revit | TFM | Config |
|-------|-----|--------|
| 2019 | net47 | R19 |
| 2023–2024 | net48 | R23 / R24 |
| 2025–2026 | net8.0-windows | R25 / R26 |

```powershell
dotnet build -c Debug.R23
dotnet build RevitBIMFusion.sln -c Release.R23   # MSI → Output/ru-RU/
```

F5, MSI install and uninstall all use `%APPDATA%\Autodesk\Revit\Addins\<year>\`. One package per Revit year. Install/uninstall drop a leftover `%ProgramData%` `.addin`. `dotnet clean` of the host removes that same APPDATA copy.

[Architecture](Docs/Architecture.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Contract](Docs/BimPluginContract.md) · [Export](Docs/Export.md) · [AutoDimension](Docs/AutoDimension.md) · [Style](STYLEGUIDE.md) · [License](LICENSE.txt)
