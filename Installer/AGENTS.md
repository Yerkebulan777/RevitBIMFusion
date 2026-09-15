# Installer — MSI (WiX 4)

> Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Версия — [`Directory.Version.props`](../Directory.Version.props).

Per-user MSI: **один пакет на год Revit** (2019, 2023, 2024, 2025, 2026). Годы ставятся независимо. Конвейер рассчитан на подписанный пакет: один embedded cab, `ProductCode` новый на каждую сборку, `UpgradeCode` неизменный **внутри года**. F5, установка и удаление используют `%APPDATA%\Autodesk\Revit\Addins\<year>\`.

WiX-проект **не входит** в `RevitBIMFusion.sln`: Visual Studio без расширения HeatWave не открывает `.wixproj` и показывает его как несовместимый. Release-сборка хоста (`Release.Rxx`) сама вызывает `.wixproj` (цель `BuildMsi`). Отключить: `-p:BuildMsi=false`.

## Структура

| Файл | Роль |
|------|------|
| `RevitBIMFusion.Installer.wixproj` | WiX 4: год из `Release.Rxx` → harvest → MSI → `Output/ru-RU/` |
| `Package.wxs` | Package / MajorUpgrade / Addins / реестр ARP |
| `Package.ru-ru.wxl` | Строки UI |
| `Directory.Build.props` | Отсекает Revit-TFM корня; импортирует версию |

Список годов живёт в `wixproj` (`TargetRevitYear` / `UpgradeCode` / `RegistryGuid` на каждую `Release.Rxx`). `Package.wxs` год не дублирует: `Addins$(var.RevitYear)` и `Payload` приходят из preprocessor. Новый год = свойства и конфигурация `Release.Rxx` в wixproj. `UpgradeCode` 2026 совпадает с прежним кросс-годовым MSI; per-user пакет не снимает старый per-machine продукт из ARP — его удаляют вручную.

## Куда ставит

`%APPDATA%\Autodesk\Revit\Addins\<year>\RevitBIMFusion.addin` и `RevitBIMFusion\*.dll` — тот же путь, что F5 (`DeployAddin`). При установке и удалении MSI снимает leftover `RevitBIMFusion.addin` из `%ProgramData%\…\Addins\<year>\` (без манифеста Revit туда не ходит). Общие папки `Addins\<year>` не удаляет.

`dotnet clean` хоста вызывает `CleanAddin` и снимает ту же копию в `%APPDATA%`, что поставил MSI. Repair выключен — восстановить файлы: снова F5 или MSI. Старая запись per-machine MSI в ARP после снятия `.addin` сама не исчезает.

## Сборка

`Release.Rxx` собирает MSI **только этого** года (`PreparePayloads` публикует один payload). Debug-конфигурации MSI не собирают.

```powershell
dotnet build RevitBIMFusion.sln -c Release.R23 # Output/ru-RU/RevitBIMFusion-*-Revit2023.msi
# MSI only: dotnet build Installer/RevitBIMFusion.Installer.wixproj -c Release.R23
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
| `Scope=perUser` | Каталог = `%APPDATA%`, как у F5. HKCU `RegistryGuid` новый относительно прежнего HKLM. |
| Suppress ICE38/64/91 | Heat ставит payload в профиль с file-KeyPath; пустой `Addins\<year>` чужих add-in не трогаем. |
| `ARPNOMODIFY` / `ARPNOREPAIR` | Repair подписанного MSI ломает ARP. |
| `CloseApplication` Revit.exe | Иначе locked DLL → 1603. |
| `MediaTemplate EmbedCab` | Подпись одного файла покрывает payload. |

Удаление: Apps & Features или `msiexec /x Output\ru-RU\RevitBIMFusion-*-Revit<year>.msi`. Revit должен быть закрыт.
