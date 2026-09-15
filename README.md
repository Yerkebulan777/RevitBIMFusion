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

F5 deploys to `%APPDATA%`. MSI is one package per Revit year and installs to `%ProgramData%\Autodesk\Revit\Addins\<year>\`. Do not keep both on a dev machine.

[Architecture](Docs/Architecture.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Contract](Docs/BimPluginContract.md) · [Export](Docs/Export.md) · [AutoDimension](Docs/AutoDimension.md) · [Style](STYLEGUIDE.md) · [License](LICENSE.txt)
