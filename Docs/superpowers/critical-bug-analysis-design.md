# Critical Bug Analysis Design

**TODO #7 — Продумать анализ критических багов при экспорте**

## Цель

Детектировать, логировать и сигнализировать о критических сбоях экспорта для последующего разбора.

## Текущая инфраструктура

Уже реализовано:
1. **`RevitProcessWatchdog`** — убивает процесс при зависании >30 мин, пишет `LogCritical` с причиной.
2. **`ErrorCollector`** — собирает per-sheet ошибки в `ExportResult.Failure`.
3. **`RevitDialogMonitor`** — логирует и автокликает диалоги Revit.
4. **`FailureService`** — обрабатывает FailuresProcessing в Revit API.
5. **Per-task логи** — каждый файл/команда пишет отдельный лог с correlationId.

## Дизайн: CrashAnalyzer

### 1. WER (Windows Error Reporting) минидампы

При падении процесса (`Kill` или `AccessViolation`) Windows может собрать минидамп, если настроить `DumpType` в реестре.

**Где настраивать:** в `Application.OnStartup`:
```csharp
// Включение минидампов для процесса — упрощает разбор падений Revit.
// Дамп пишется в %LOCALAPPDATA%\CrashDumps\<process>.dmp
using (var key = Registry.CurrentUser.CreateSubKey(
    @"SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\Revit.exe"))
{
    key.SetValue("DumpType", 2, RegistryValueKind.DWord); // Full dump
    key.SetValue("DumpCount", 3, RegistryValueKind.DWord); // Keep last 3
}
```

### 2. Health-логи

Добавить в `ExportResult` флаг `IsCritical` для сбоев, которые:
- Привели к убийству процесса (`RevitProcessWatchdog`).
- Оставили Revit в нестабильном состоянии (`ResetToDefaults` не выполнен).
- Вызвали потерю данных (частичный merge без ошибки).

### 3. Sentinel-файл

Перед запуском экспорта создавать `.health`-файл в temp-папке, удалять после успеха.
При старте проверять: если `.health` есть → предыдущий запуск аварийно завершился.

```csharp
// Пример:
string healthFile = Path.Combine(Path.GetTempPath(), "RevitBIMFusion", "health.check");
if (File.Exists(healthFile))
{
    logger.LogWarning("Previous run crashed: health file found at {Path}", healthFile);
    // Анализ последнего per-task лога
}
```

### 4. Агрегация логов

Раз в N запусков (или по запросу) собирать сводку:
- Последние 10 per-task логов.
- Минидампы из `CrashDumps`.
- WER-отчёты из `%LOCALAPPDATA%\Microsoft\Windows\WER\ReportArchive`.

### Приоритет реализации

1. **Высокий:** Sentinel-файл (+1 день на реализацию).
2. **Средний:** Health-логи в ExportResult (+2 дня).
3. **Низкий:** WER минидампы и агрегация (+3 дня, требует прав администратора для чтения дампов).
