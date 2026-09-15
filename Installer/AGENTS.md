# Installer — MSI (WiX 4)

> Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Версия — [`Directory.Version.props`](../Directory.Version.props).

Per-machine MSI для Revit 2019, 2023, 2024, 2025, 2026. Конвейер рассчитан на подписанный пакет: один embedded cab, `ProductCode` новый на каждую сборку, `UpgradeCode` неизменный.

## Структура

| Файл | Роль |
|------|------|
| `RevitBIMFusion.Installer.wixproj` | WiX 4: годы Revit → harvest → MSI → подпись |
| `Package.wxs` | Package / MajorUpgrade / Addins / реестр ARP |
| `Package.ru-ru.wxl` | Строки UI |
| `Directory.Build.props` | Отсекает Revit-TFM корня; импортирует версию |

Список годов живёт в `RevitYear` внутри wixproj. Harvest, bind path и `Payload20xx` preprocessor variables строятся из него. WiX не умеет цикл по годам: `Package.wxs` держит явные `Directory Id="Addins20xx"` и `ComponentGroupRef Id="Payload20xx"` — новый год = `RevitYear` + оба списка в `Package.wxs`.

## Куда ставит

`%ProgramData%\Autodesk\Revit\Addins\<year>\RevitBIMFusion.addin` и `RevitBIMFusion\*.dll`. F5-деплой Nice3point идёт в `%APPDATA%`; Revit читает оба места — на машине разработчика не держите MSI и F5 одновременно.

Не удаляет общие папки `Autodesk\Revit\Addins\<year>` (там могут быть чужие add-in).

## Сборка

```powershell
dotnet build Installer/RevitBIMFusion.Installer.wixproj -c Release
```

Собирает `Release.R19`…`Release.R26` с `PublishAddin=true`, `DeployAddin=false`:

- `Installer/bin/x64/Release/ru-RU/RevitBIMFusion.msi`
- копия `artifacts/RevitBIMFusion-<VersionPrefix>[-suffix].msi`

Проект **не** входит в Build solution-конфигураций `Debug.Rxx` / `Release.Rxx`.

## Подпись

`SignThumbprint` (сертификат в store) или `SignPfxPath` включает `SignOutput`: сначала `signtool` SHA256 по payload `*.dll`, затем WiX SDK hook `SignMsi` ставит Authenticode на MSI.

```powershell
dotnet build Installer/RevitBIMFusion.Installer.wixproj -c Release -p:SignThumbprint=<thumbprint>
```

После подписи MSI не перезаписывать.

## Upgrade / uninstall

| Инвариант | Зачем |
|-----------|--------|
| `UpgradeCode` = `A4C8E2F1-9B3D-4E7A-8C15-6F2D90B4A1E8` | Не менять. |
| `ProductCode` авто | Каждый MSI — major upgrade. |
| `AllowSameVersionUpgrades` | Переустановка того же X.Y.Z снимает старый продукт. |
| Heat `Guid="*"` | GUID компонента от пути. `-gg` ломает uninstall. |
| `Scope=perMachine` | Смешение per-user/per-machine даёт «не удаляется». |
| `ARPNOMODIFY` / `ARPNOREPAIR` | Repair подписанного MSI ломает ARP. |
| `CloseApplication` Revit.exe | Иначе locked DLL → 1603. |
| `MediaTemplate EmbedCab` | Подпись одного файла покрывает payload. |

Удаление: Apps & Features или `msiexec /x artifacts\RevitBIMFusion-*.msi`. Revit должен быть закрыт.
