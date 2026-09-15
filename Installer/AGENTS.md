# Installer — MSI (WiX 4)

> Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Версия — [`Directory.Version.props`](../Directory.Version.props).

Per-machine MSI: **один пакет на год Revit** (2019, 2023, 2024, 2025, 2026). Годы ставятся независимо. Конвейер рассчитан на подписанный пакет: один embedded cab, `ProductCode` новый на каждую сборку, `UpgradeCode` неизменный **внутри года**.

## Структура

| Файл | Роль |
|------|------|
| `RevitBIMFusion.Installer.wixproj` | WiX 4: год из `Release.Rxx` → harvest → MSI → `Output/ru-RU/` |
| `Package.wxs` | Package / MajorUpgrade / Addins / реестр ARP |
| `Package.ru-ru.wxl` | Строки UI |
| `Directory.Build.props` | Отсекает Revit-TFM корня; импортирует версию |

Список годов живёт в `wixproj` (`TargetRevitYear` / `UpgradeCode` / `RegistryGuid` на каждую `Release.Rxx`). `Package.wxs` год не дублирует: `Addins$(var.RevitYear)` и `Payload` приходят из preprocessor. Новый год = свойства в wixproj + конфигурация `Release.Rxx` в solution. `UpgradeCode` 2026 совпадает с прежним кросс-годовым MSI — `Release.R26` его заменяет.

## Куда ставит

`%ProgramData%\Autodesk\Revit\Addins\<year>\RevitBIMFusion.addin` и `RevitBIMFusion\*.dll`. F5-деплой Nice3point идёт в `%APPDATA%`; Revit читает оба места — на машине разработчика не держите MSI и F5 одновременно.

Не удаляет общие папки `Autodesk\Revit\Addins\<year>` (там могут быть чужие add-in).

## Сборка

`Release.Rxx` собирает MSI **только этого** года (`PreparePayloads` публикует один payload). Debug-конфигурации MSI не собирают.

```powershell
dotnet build RevitBIMFusion.sln -c Release.R23   # Output/ru-RU/RevitBIMFusion-*-Revit2023.msi
```

## Подпись

`SignThumbprint` **или** `SignPfxPath` (не оба) включает `SignOutput`: сначала `signtool` SHA256 по payload `*.dll`, затем WiX SDK hook `SignMsi` ставит Authenticode на MSI.

```powershell
dotnet build RevitBIMFusion.sln -c Release.R23 -p:SignThumbprint=<thumbprint>
```

После подписи MSI не перезаписывать.

## Upgrade / uninstall

| Инвариант | Зачем |
|-----------|--------|
| `UpgradeCode` уникален на год | Не менять после первого релиза этого года. |
| `ProductCode` авто | Каждый MSI — major upgrade внутри года. |
| `AllowSameVersionUpgrades` | Переустановка того же X.Y.Z снимает старый продукт этого года. |
| Heat `Guid="*"` | GUID компонента от пути. `-gg` ломает uninstall. |
| `Scope=perMachine` | Смешение per-user/per-machine даёт «не удаляется». |
| `ARPNOMODIFY` / `ARPNOREPAIR` | Repair подписанного MSI ломает ARP. |
| `CloseApplication` Revit.exe | Иначе locked DLL → 1603. |
| `MediaTemplate EmbedCab` | Подпись одного файла покрывает payload. |

Удаление: Apps & Features или `msiexec /x Output\ru-RU\RevitBIMFusion-*-Revit<year>.msi`. Revit должен быть закрыт.
