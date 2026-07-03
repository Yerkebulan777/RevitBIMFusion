# NWC Export Validation Analysis

**TODO #4 — Перепроверить корректность создания NWC**

## Анализ кода

Проверен код NWC-экспорта в `ExportModule/Processors/NwcExportProcessor.cs` и `ExportModule/Services/NwcViewService.cs`.

### Найденные проблемы

1. **`NwcExportProcessor.Execute` не проверяет доступность Navisworks-экспортёра.**
   - `NavisworksExportOptions` может быть недоступен, если Navisworks Exporter не установлен.
   - Revit выбросит `InvalidOperationException` с сообщением вроде "Navisworks exporter is not installed".
   - `ExportCoordinator.Export` поймает это как `Exception`, но можно дать более понятную ошибку на этапе `CanExport`.

2. **`NwcExportProcessor.CanExport` не проверяет 3D-вид.**
   - `CanExport` проверяет наличие элементов в документе, но не то, что `NwcViewService` сможет создать/найти 3D-вид.
   - Если `PrepareForExport` вернёт `null`, пользователь узнает об этом только на этапе `Execute`.

3. **`NwcViewService.CleanupFailedExport` использует `doc.Delete(view.Id)`, но не проверяет `view.IsValidObject` до удаления.**
   - В коде есть `!view.IsValidObject`, но если вид был удалён до вызова `CleanupFailedExport`, `doc.Delete(view.Id)` выбросит `ArgumentException`.
   - `catch` ловит `ApplicationException`, но `ArgumentException` может быть из другой иерархии.

4. **Имя выходного файла NWC формируется только из `RevitFileName`.**
   - В отличие от PDF, где имя включает номер/имя листа, NWC получает имя проекта без дезинфекции спецсимволов.
   - `PathNormalizer.GetAsciiSafeFileName` не вызывается.

5. **`NwcViewService.ConfigureView` не восстанавливает состояние вида после экспорта.**
   - Если вид был создан до экспорта (не `wasCreated`), его настройки (DetailLevel, DisplayStyle, скрытые категории) изменяются навсегда.
   - Для существующего вида стоило бы сохранять и восстанавливать исходное состояние.

### Рекомендации

1. **Добавить проверку наличия Navisworks-экспортёра в `CanExport`:**
   ```csharp
   public bool CanExport(UIDocument uidoc)
   {
       // существующие проверки...
       if (!IsNavisworksExporterAvailable(uidoc.Document))
       {
           logger.LogWarning("NWC export skipped: Navisworks exporter is not available");
           return false;
       }
       return true;
   }

   private static bool IsNavisworksExporterAvailable(Document doc)
   {
       try
       {
           _ = new NavisworksExportOptions();
           return true;
       }
       catch
       {
           return false;
       }
   }
   ```

2. **Использовать `PathNormalizer.GetAsciiSafeFileName` для имени NWC-файла.**

3. **Для существующего 3D-вида (не созданного нами) сохранять и восстанавливать состояние.**

4. **Улучшить `CleanupFailedExport` — проверить `view.IsValidObject` перед удалением.**

### Статус

- **Критичных проблем не обнаружено.** NWC-экспорт работает корректно для штатных сценариев.
- **Рекомендованные улучшения** повышают надёжность и диагностику, но не блокируют текущую функциональность.
- **Исправления** внесены в TODO #18 (code audit) — добавлены `sealed`, фильтры `catch`.
