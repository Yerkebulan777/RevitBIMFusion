# Installer

При сборке хоста в `Release.Rxx` создаётся один русскоязычный per-user MSI для выбранного года Revit в `Output/ru-RU/`. Отключить упаковку можно свойством `-p:BuildMsi=false`. `major.minor` и суффикс берутся из [Directory.Version.props](../Directory.Version.props), третье число — это `git rev-list --count HEAD` (нужна полная история git). Незакоммиченные правки номер не меняют. Прямая сборка `wixproj`, минуя хост, оставляет `0.5.0`.

- [Генератор WixSharp](Generator/Program.cs) адаптирован из [Nice3point RevitTemplates](https://github.com/Nice3point/RevitTemplates/tree/d703757a01e2cde2eb5392cd59666e6b0e78cf6/source/Nice3point.Revit.Templates/Nice3point.Revit.AddIn.Solution/installer). WiX SDK компилирует сгенерированную разметку и [правила обслуживания установки](Maintenance.wxs).
- Сборка публикует файлы в `obj/payload/<year>/`. В MSI два встроенных CAB: сначала файлы надстройки, затем `.addin`. Путь установки совпадает с F5: `%APPDATA%\Autodesk\Revit\Addins\<year>\`.
- Семейства из `ClashWorksModule/Families/*.rfa` попадают в `RevitBIMFusion\Families\`. ClashWorks загружает нужное семейство в транзакции размещения отверстия и заменяет одноимённое, если в модели нет штампа этого файла (размер и время записи). После обновления плагина семейство перезагружается при следующем размещении. Файл, сохранённый в новой версии Revit, исключайте для старых годов условием в `ClashWorksModule.csproj`.
- Сохраняйте `UpgradeCode` и `RegistryGuid` для каждого года. Новый `ProductCode` и `AllowSameVersionUpgrades` позволяют переустановить ту же версию. Автоматические GUID файлов зависят от пути установки.
- `SignThumbprint` или `SignPfxPath` включает подпись DLL перед упаковкой и подпись готового MSI. Шаги выпуска в [CONTRIBUTING.md](../CONTRIBUTING.md#release-versioning--process).
- Установка и удаление предлагают закрыть Revit и удаляют прежний манифест RevitBIMFusion из `%ProgramData%\Autodesk\Revit\Addins\<year>\`. Изменение состава и восстановление отключены.
