# Installer — MSI (WiX 4)

> Версия — [`Directory.Version.props`](../Directory.Version.props).

Per-user MSI, **один пакет на год Revit**, один embedded cab, путь как у F5: `%APPDATA%\Autodesk\Revit\Addins\<year>\`. Проект **не в** `RevitBIMFusion.sln` (VS без HeatWave). MSI собирает `Release.Rxx` хоста (`dotnet build RevitBIMFusion.sln -c Release.R23`; отключить — `-p:BuildMsi=false`). Годы — в `wixproj`, `Package.wxs` их не дублирует.

- Подпись: `SignThumbprint` **или** `SignPfxPath` → `signtool` DLL, затем Authenticode MSI. После подписи MSI не перезаписывать.
- Установка/удаление снимает leftover `.addin` из `%ProgramData%\…\Addins\<year>\`; `dotnet clean` хоста — APPDATA-копию. Repair выключен.
- Удаление: `msiexec /x Output\ru-RU\RevitBIMFusion-*-Revit<year>.msi`, Revit закрыт. Старый per-machine из ARP per-user MSI не снимает.

| Инвариант                                                    | Зачем                                             |
| ------------------------------------------------------------ | ------------------------------------------------- |
| `UpgradeCode` уникален на год; `ProductCode` новый на сборку | `UpgradeCode` не менять после первого релиза года |
| Heat `Guid="*"`                                              | `-gg` ломает uninstall                            |
| `Scope=perUser`                                              | как F5; HKCU `RegistryGuid`                       |
| Suppress ICE38/64/91                                         | payload в профиле; чужие add-in не трогаем        |
| `ARPNOMODIFY` / `ARPNOREPAIR`                                | Repair подписанного MSI ломает ARP                |
| `CloseApplication` Revit.exe                                 | иначе 1603                                        |
| `AllowSameVersionUpgrades`                                   | тот же X.Y.Z снимает старый продукт года          |
