# Installer — MSI (WiX 4)

> Версия: [`Directory.Version.props`](../Directory.Version.props). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Per-user MSI: **один пакет на год Revit**. `UpgradeCode` неизменен внутри года; `ProductCode` новый на каждую сборку. Один embedded cab. Путь как F5: `%APPDATA%\Autodesk\Revit\Addins\<year>\`.

Проект **не в** `RevitBIMFusion.sln` (VS без HeatWave). `Release.Rxx` хоста собирает MSI (`-p:BuildMsi=false` отключить). Годы — в `wixproj`; `Package.wxs` год не дублирует.

```powershell
dotnet build RevitBIMFusion.sln -c Release.R23
```

Подпись: `SignThumbprint` **или** `SignPfxPath` → `signtool` DLL, затем Authenticode MSI. После подписи MSI не перезаписывать.

Установка/удаление снимает leftover `.addin` из `%ProgramData%\…\Addins\<year>\`. `dotnet clean` хоста снимает APPDATA-копию. Repair выключен.

| Инвариант | Зачем |
|-----------|--------|
| `UpgradeCode` уникален на год | Не менять после первого релиза года |
| Heat `Guid="*"` | `-gg` ломает uninstall |
| `Scope=perUser` | Как F5; HKCU `RegistryGuid` |
| Suppress ICE38/64/91 | payload в профиле; чужие add-in не трогаем |
| `ARPNOMODIFY` / `ARPNOREPAIR` | Repair подписанного MSI ломает ARP |
| `CloseApplication` Revit.exe | иначе 1603 |
| `AllowSameVersionUpgrades` | тот же X.Y.Z снимает старый продукт года |

Удаление: `msiexec /x Output\ru-RU\RevitBIMFusion-*-Revit<year>.msi`. Revit закрыт. Per-user MSI не снимает старый per-machine из ARP.
