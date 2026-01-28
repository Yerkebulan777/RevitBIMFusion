using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace CommonUtils.Diagnostics
{
    public sealed class DependencyAnalysisResult(AssemblyName reference, bool isLoaded, string? loadedVersion, bool isMissing, bool hasConflict, string? error)
    {
        public AssemblyName Reference { get; } = reference;
        public bool IsLoaded { get; } = isLoaded;
        public string? LoadedVersion { get; } = loadedVersion;
        public bool IsMissing { get; } = isMissing;
        public bool HasConflict { get; } = hasConflict;
        public string? Error { get; } = error;
    }


    public sealed class AssemblyDependencyInspector(ILogger logger)
    {
        private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        /// <summary>
        /// Выполняет анализ зависимостей сборок и выводит найденные проблемы.
        /// </summary>
        public StringBuilder Analyze(Assembly assembly)
        {
            Stopwatch sw = Stopwatch.StartNew();
            StringBuilder sb = new();

            try
            {
                AssemblyName name = assembly.GetName();

                _ = sb.AppendLine();
                _ = sb.AppendLine("Assembly: " + name.Name);
                _ = sb.AppendLine("Version: " + name.Version);
                _ = sb.AppendLine("Location: " + assembly.Location);
                _ = sb.AppendLine();

                // Отбрасываем только системныеDependencies
                AssemblyName[] refs = assembly.GetReferencedAssemblies().Where(r => !IsSystemAssembly(r.Name)).ToArray();

                DependencyAnalysisResult[] results = refs.Select(CheckDependency).ToArray();

                _logger.LogInformation("Analyzing {Count} dependencies", refs.Length);

                // Сводка
                int total = results.Length;
                int loaded = results.Count(r => r.IsLoaded);
                int missing = results.Count(r => r.IsMissing);
                int conflicts = results.Count(r => r.HasConflict);

                _ = sb.AppendLine(string.Format("Total: {0} | Loaded: {1} | Missing: {2} | Conflicts: {3}", total, loaded, missing, conflicts));

                // Проблемные зависимости
                List<DependencyAnalysisResult> problematic = results.Where(r => r.IsMissing || r.HasConflict || !string.IsNullOrEmpty(r.Error)).ToList();

                if (problematic.Any())
                {
                    _ = sb.AppendLine("Issues:");

                    foreach (DependencyAnalysisResult r in problematic)
                    {
                        _ = sb.AppendLine("  " + r.Reference.Name + " (" + r.Reference.Version + ")");

                        if (r.IsMissing)
                        {
                            _ = sb.AppendLine("    - Missing");
                        }

                        if (r.HasConflict)
                        {
                            _ = sb.AppendLine("    - Version conflict: loaded " + r.LoadedVersion);
                        }

                        if (!string.IsNullOrEmpty(r.Error))
                        {
                            _ = sb.AppendLine("    - Error: " + r.Error);
                        }
                    }
                    _ = sb.AppendLine();
                }

                // Конфликты версий в AppDomain
                List<(string name, List<string> versions)> conflictsList = FindVersionConflicts();

                if (conflictsList.Any())
                {
                    _ = sb.AppendLine("Version Conflicts:");
                    foreach ((string name, List<string> versions) c in conflictsList)
                    {
                        _ = sb.AppendLine("  " + c.name + ": " + string.Join(", ", c.versions));
                    }
                    _ = sb.AppendLine();
                }

                sw.Stop();

                _ = sb.AppendLine("Analysis time: " + sw.ElapsedMilliseconds + "ms");

                _logger.LogInformation("Analysis completed in {ElapsedMs}ms", sw.ElapsedMilliseconds);

                return sb;
            }
            catch (Exception ex)
            {
                _ = sb.AppendLine("Analysis failed: " + ex.Message);
                _logger.LogError(ex, "Analysis failed");
                return sb;
            }
        }

        /// <summary>
        /// Проверяет доступность и корректность конкретной зависимости.
        /// </summary>
        private DependencyAnalysisResult CheckDependency(AssemblyName refName)
        {
            try
            {
                Assembly loaded = Assembly.Load(refName);
                string? loadedVer = loaded.GetName().Version?.ToString();
                bool hasConflict = loaded.GetName().Version != refName.Version;

                if (hasConflict)
                {
                    string name = refName.Name ?? "Unknown";
                    string expectedVer = refName.Version?.ToString() ?? "Unknown";
                    string actualVer = loadedVer ?? "Unknown";
                    _logger.LogWarning("Conflict: {Name} expects {ExpectedVersion}, loaded {ActualVersion}", name, expectedVer, actualVer);
                }

                return new DependencyAnalysisResult(refName, true, loadedVer, false, hasConflict, default);
            }
            catch (FileNotFoundException)
            {
                _logger.LogError("Missing: {Name}", refName.Name);
                return new DependencyAnalysisResult(refName, false, default, true, false, default);
            }
            catch (Exception ex)
            {
                return new DependencyAnalysisResult(refName, false, default, false, false, ex.Message);
            }
        }

        /// <summary>
        /// Ищет конфликты версий загруженных сборок в текущем домене приложений.
        /// </summary>
        private List<(string name, List<string> versions)> FindVersionConflicts()
        {
            return AppDomain.CurrentDomain
                .GetAssemblies()
                .Select(a => a.GetName())
                .Where(n => !string.IsNullOrEmpty(n.Name) && !IsSystemAssembly(n.Name))
                .GroupBy(n => n.Name!, n => n.Version?.ToString() ?? "Unknown")
                .Select(g => new { name = g.Key, versions = g.Distinct().OrderBy(v => v).ToList() })
                .Where(t => t.versions.Count > 1)
                .OrderBy(t => t.name)
                .Select(t => (t.name, t.versions))
                .ToList();
        }

        /// <summary>
        /// Проверяет, относится ли сборка к системным.
        /// </summary>
        private static bool IsSystemAssembly(string? name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            // Исключаем WPF UI - это наша зависимость, а не системная
            if (name.StartsWith("Wpf.Ui", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Системные сборки .NET Framework и .NET Core
            return name.StartsWith("System", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Microsoft.CSharp", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Microsoft.VisualBasic", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Microsoft.Win32", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase)
                || name.Contains("mscorlib", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("WindowsBase", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("PresentationCore", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("PresentationFramework", StringComparison.OrdinalIgnoreCase);
        }

    }

}
