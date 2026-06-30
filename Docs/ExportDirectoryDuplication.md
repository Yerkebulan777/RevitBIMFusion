# Директории экспорта

> **Статус: решено.** `SheetProcessorBase.Execute` один раз вычисляет директорию через `GetExportDirectory`, создаёт её через `DirectoryLocator.EnsureCreated` и передаёт готовый путь в `ExportCore`.

## Итог

Дублирование расчёта путей в листовых процессорах устранено. Разная структура папок для DWG, PDF и NWC остаётся намеренной: форматы сохраняют разные типы результата.

`BaseExportDirectory` — это директория раздела внутри проекта. Например, для исходного файла `B:\001_GreenLine Garden\01_PROJECT\III_1_AS\01_RVT\2443_01_02_S1_AR01_01_M3.rvt`:

- `001_GreenLine Garden` — проект;
- `01_PROJECT` — папка проектной документации;
- `III_1_AS` — раздел;
- `01_RVT` — папка исходных RVT-файлов;
- `BaseExportDirectory` — `B:\001_GreenLine Garden\01_PROJECT\III_1_AS`.

`DirectoryLocator.GetBaseExportDirectory(revitFilePath)` поднимается от исходного RVT-файла до ближайшей `01_PROJECT` и возвращает дочернюю папку раздела, если её имя совпадает с одним из суффиксов разделов: `AR`, `AS`, `APT`, `KJ`, `KR`, `KG`, `OV`, `VK`, `EOM`, `EM`, `PS`, `SS`, `OViK`, `BIM`. Если путь не соответствует проектной структуре, остаётся старый безопасный fallback: `{RevitFolder}/Export`.

| Формат | Процессор | Путь | Причина |
|--------|-----------|------|---------|
| DWG | `DwgExportProcessor` | `BaseExportDirectory/02_DWG/{FileName}/{SafeSheetName}.dwg` | Один файл на лист, нужна группировка по модели |
| PDF | `PrinterPdfProcessor` | `BaseExportDirectory/03_PDF/{FileName}.pdf` | Все листы объединяются в один PDF |
| NWC | `NwcExportProcessor` | `BaseExportDirectory/05_NWC/{FileName}.nwc` | Экспорт не связан с листами и не наследует `SheetProcessorBase` |

## Текущий контракт

- `ExportRequest.FromDocument` один раз задаёт `BaseExportDirectory` через `DirectoryLocator.GetBaseExportDirectory`.
- `SheetProcessorBase.Execute` отвечает за общий путь листового экспорта.
- `DwgExportProcessor` и `PrinterPdfProcessor` только задают свою директорию через `GetExportDirectory`.
- `ExportCore` получает уже созданную директорию и не пересчитывает путь.
- `NwcExportProcessor` создаёт директорию сам, потому что не работает с листами.
