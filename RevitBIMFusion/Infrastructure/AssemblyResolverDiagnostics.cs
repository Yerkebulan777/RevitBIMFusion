using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NLog;

namespace RevitBoost.Infrastructure;

/// <summary>
/// Утилита для диагностики и отладки системы разрешения зависимостей.
/// Предоставляет инструменты для анализа загруженных сборок и поиска проблем.
/// </summary>
public static class AssemblyResolverDiagnostics
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// Генерирует детальный отчёт о состоянии системы разрешения зависимостей.
    /// </summary>
    /// <returns>Строка с детальным отчётом.</returns>
    public static string GenerateDiagnosticReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== DIAGNOSTIC REPORT: Assembly Resolver ===");
        sb.AppendLine($"Дата и время: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();

        // Информация о приложении
        sb.AppendLine("--- Application Information ---");
        sb.AppendLine($"AppDomain: {AppDomain.CurrentDomain.FriendlyName}");
        sb.AppendLine($"Base Directory: {AppDomain.CurrentDomain.BaseDirectory}");
        sb.AppendLine($"Is FullyTrusted: {AppDomain.CurrentDomain.IsFullyTrusted}");
        sb.AppendLine();

        // Информация о загруженных сборках
        sb.AppendLine("--- Loaded Assemblies ---");
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .OrderBy(a => a.GetName().Name)
            .ToList();

        sb.AppendLine($"Всего загружено: {assemblies.Count}");
        sb.AppendLine();

        foreach (var assembly in assemblies)
        {
            try
            {
                var name = assembly.GetName();
                sb.AppendLine($"  • {name.Name}");
                sb.AppendLine($"    Version: {name.Version}");
                sb.AppendLine($"    Location: {(assembly.IsDynamic ? "<dynamic>" : assembly.Location)}");

                var publicKeyToken = name.GetPublicKeyToken();
                if (publicKeyToken != null && publicKeyToken.Length > 0)
                {
                    sb.AppendLine($"    PublicKeyToken: {BitConverter.ToString(publicKeyToken).Replace("-", "")}");
                }

                sb.AppendLine();
            }
            catch (Exception ex)
            {
                sb.AppendLine($"    Error: {ex.Message}");
                sb.AppendLine();
            }
        }

        // Информация о путях поиска
        sb.AppendLine("--- AssemblyResolver Information ---");
        try
        {
            var resolver = AssemblyResolver.Instance;
            var loadedAssemblies = resolver.GetLoadedAssemblies();
            sb.AppendLine($"Сборок загружено через Resolver: {loadedAssemblies.Count}");

            foreach (var assemblyName in loadedAssemblies)
            {
                sb.AppendLine($"  • {assemblyName}");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"Ошибка получения информации о Resolver: {ex.Message}");
        }

        sb.AppendLine();
        sb.AppendLine("=== END OF DIAGNOSTIC REPORT ===");

        return sb.ToString();
    }

    /// <summary>
    /// Сохраняет диагностический отчёт в файл.
    /// </summary>
    /// <param name="filePath">Путь к файлу для сохранения. Если null, использует путь по умолчанию.</param>
    public static void SaveDiagnosticReport(string? filePath = null)
    {
        try
        {
            if (string.IsNullOrEmpty(filePath))
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var diagnosticsDir = Path.Combine(localAppData, "RevitBoost", "Diagnostics");
                Directory.CreateDirectory(diagnosticsDir);

                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                filePath = Path.Combine(diagnosticsDir, $"AssemblyResolver_Diagnostic_{timestamp}.txt");
            }

            var report = GenerateDiagnosticReport();
            File.WriteAllText(filePath, report);

            Logger.Info("Диагностический отчёт сохранён: {0}", filePath);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при сохранении диагностического отчёта");
        }
    }

    /// <summary>
    /// Проверяет наличие всех критических зависимостей.
    /// </summary>
    /// <returns>Список отсутствующих зависимостей.</returns>
    public static List<string> CheckCriticalDependencies()
    {
        var criticalDependencies = new[]
        {
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.DependencyInjection",
            "Newtonsoft.Json",
            "NLog",
            "CommunityToolkit.Mvvm"
        };

        var missing = new List<string>();
        var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var dependency in criticalDependencies)
        {
            if (!loadedAssemblies.Contains(dependency))
            {
                missing.Add(dependency);
                Logger.Warn("Критическая зависимость не загружена: {0}", dependency);
            }
        }

        if (missing.Count == 0)
        {
            Logger.Info("Все критические зависимости загружены успешно");
        }
        else
        {
            Logger.Warn("Обнаружены отсутствующие критические зависимости: {0}", string.Join(", ", missing));
        }

        return missing;
    }

    /// <summary>
    /// Проверяет конфликты версий загруженных сборок.
    /// </summary>
    /// <returns>Список конфликтующих сборок.</returns>
    public static List<AssemblyConflict> DetectVersionConflicts()
    {
        var conflicts = new List<AssemblyConflict>();
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        var assemblyGroups = assemblies
            .Where(a => !a.IsDynamic)
            .GroupBy(a => a.GetName().Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);

        foreach (var group in assemblyGroups)
        {
            var versions = group.Select(a => a.GetName().Version).Distinct().ToList();
            if (versions.Count > 1)
            {
                var conflict = new AssemblyConflict
                {
                    AssemblyName = group.Key!,
                    Versions = versions.Select(v => v?.ToString() ?? "unknown").ToList(),
                    Locations = group.Select(a => a.Location).ToList()
                };

                conflicts.Add(conflict);
                Logger.Warn("Обнаружен конфликт версий для сборки: {0}, Версии: {1}",
                    conflict.AssemblyName,
                    string.Join(", ", conflict.Versions));
            }
        }

        return conflicts;
    }

    /// <summary>
    /// Выполняет тест производительности системы разрешения зависимостей.
    /// </summary>
    public static PerformanceTestResult RunPerformanceTest()
    {
        var result = new PerformanceTestResult();
        var sw = Stopwatch.StartNew();

        try
        {
            // Тест 1: Загрузка известной сборки
            sw.Restart();
            var assembly1 = AssemblyLoadHelper.TryLoadAssembly("System.Core");
            result.KnownAssemblyLoadTime = sw.Elapsed;
            result.KnownAssemblyLoaded = assembly1 != null;

            // Тест 2: Проверка загруженной сборки (должна быть в кэше)
            sw.Restart();
            var isLoaded = AssemblyLoadHelper.IsAssemblyLoaded("System.Core");
            result.CacheCheckTime = sw.Elapsed;
            result.CacheWorking = isLoaded;

            // Тест 3: Попытка загрузки несуществующей сборки
            sw.Restart();
            var assembly2 = AssemblyLoadHelper.TryLoadAssembly("NonExistentAssembly12345");
            result.NonExistentAssemblyLoadTime = sw.Elapsed;
            result.NonExistentAssemblyHandled = assembly2 == null;

            Logger.Info("Тест производительности завершён. " +
                       "Известная сборка: {0}ms, Проверка кэша: {1}ms, Несуществующая: {2}ms",
                result.KnownAssemblyLoadTime.TotalMilliseconds,
                result.CacheCheckTime.TotalMilliseconds,
                result.NonExistentAssemblyLoadTime.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при выполнении теста производительности");
        }

        return result;
    }

    /// <summary>
    /// Выполняет комплексную проверку здоровья системы разрешения зависимостей.
    /// </summary>
    /// <returns>Результат проверки здоровья.</returns>
    public static HealthCheckResult PerformHealthCheck()
    {
        var result = new HealthCheckResult
        {
            Timestamp = DateTime.Now
        };

        try
        {
            // Проверка критических зависимостей
            var missingDependencies = CheckCriticalDependencies();
            result.MissingCriticalDependencies = missingDependencies;
            result.HasMissingDependencies = missingDependencies.Count > 0;

            // Проверка конфликтов версий
            var conflicts = DetectVersionConflicts();
            result.VersionConflicts = conflicts;
            result.HasVersionConflicts = conflicts.Count > 0;

            // Проверка производительности
            var perfTest = RunPerformanceTest();
            result.PerformanceTest = perfTest;

            // Общая оценка здоровья
            result.IsHealthy = !result.HasMissingDependencies &&
                              !result.HasVersionConflicts &&
                              perfTest.KnownAssemblyLoaded &&
                              perfTest.CacheWorking;

            if (result.IsHealthy)
            {
                Logger.Info("Health Check: Система разрешения зависимостей работает корректно");
            }
            else
            {
                Logger.Warn("Health Check: Обнаружены проблемы в системе разрешения зависимостей");
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при выполнении Health Check");
            result.IsHealthy = false;
        }

        return result;
    }
}

/// <summary>
/// Представляет конфликт версий сборки.
/// </summary>
public class AssemblyConflict
{
    public string AssemblyName { get; set; } = string.Empty;
    public List<string> Versions { get; set; } = new();
    public List<string> Locations { get; set; } = new();
}

/// <summary>
/// Результат теста производительности.
/// </summary>
public class PerformanceTestResult
{
    public TimeSpan KnownAssemblyLoadTime { get; set; }
    public bool KnownAssemblyLoaded { get; set; }

    public TimeSpan CacheCheckTime { get; set; }
    public bool CacheWorking { get; set; }

    public TimeSpan NonExistentAssemblyLoadTime { get; set; }
    public bool NonExistentAssemblyHandled { get; set; }
}

/// <summary>
/// Результат проверки здоровья системы.
/// </summary>
public class HealthCheckResult
{
    public DateTime Timestamp { get; set; }
    public bool IsHealthy { get; set; }
    public bool HasMissingDependencies { get; set; }
    public List<string> MissingCriticalDependencies { get; set; } = new();
    public bool HasVersionConflicts { get; set; }
    public List<AssemblyConflict> VersionConflicts { get; set; } = new();
    public PerformanceTestResult? PerformanceTest { get; set; }
}
