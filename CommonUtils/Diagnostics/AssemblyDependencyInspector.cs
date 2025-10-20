using CommonUtils.Logger;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace CommonUtils.Diagnostics
{
    public sealed record DependencyAnalysisResult(AssemblyName Reference, bool IsLoaded, string LoadedVersion, bool IsMissing, bool HasConflict, string Error);


    public sealed class AssemblyDependencyInspector(IModuleLogger logger)
    {
        private readonly IModuleLogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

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

                // Отбрасываем только системные зависимости
                AssemblyName[] refs = [.. assembly.GetReferencedAssemblies().Where(r => !IsSystemAssembly(r.Name))];

                DependencyAnalysisResult[] results = [.. refs.Select(CheckDependency)];

                _logger.Information("Analyzing {0} dependencies", refs.Length);

                // Сводка
                int total = results.Length;
                int loaded = results.Count(r => r.IsLoaded);
                int missing = results.Count(r => r.IsMissing);
                int conflicts = results.Count(r => r.HasConflict);

                _ = sb.AppendLine(string.Format("Total: {0} | Loaded: {1} | Missing: {2} | Conflicts: {3}", total, loaded, missing, conflicts));

                // Проблемные зависимости
                List<DependencyAnalysisResult> problematic = [.. results.Where(r => r.IsMissing || r.HasConflict || !string.IsNullOrEmpty(r.Error))];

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

                _logger.Information("Analysis completed in {0}ms", sw.ElapsedMilliseconds);

                return sb;
            }
            catch (Exception ex)
            {
                _ = sb.AppendLine("Analysis failed: " + ex.Message);
                _logger.Error(ex, "Analysis failed");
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
                    _logger.Warning("Conflict: {0} expects {1}, loaded {2}", refName.Name, refName.Version, loadedVer);
                }

                return new DependencyAnalysisResult(refName, true, loadedVer ?? string.Empty, false, hasConflict, null);
            }
            catch (FileNotFoundException)
            {
                _logger.Error("Missing: {0}", refName.Name);
                return new DependencyAnalysisResult(refName, false, null, true, false, null);
            }
            catch (Exception ex)
            {
                return new DependencyAnalysisResult(refName, false, null, false, false, ex.Message);
            }
        }

        /// <summary>
        /// Ищет конфликты версий загруженных сборок в текущем домене приложений.
        /// </summary>
        private List<(string name, List<string> versions)> FindVersionConflicts()
        {
            return [.. AppDomain.CurrentDomain
                .GetAssemblies()
                .Select(a => a.GetName())
                .Where(n => !IsSystemAssembly(n.Name))
                .GroupBy(n => n.Name, n => n.Version?.ToString() ?? "Unknown")
                .Select(g => (name: g.Key, versions: g.Distinct().OrderBy(v => v).ToList()))
                .Where(t => t.versions.Count > 1)
                .OrderBy(t => t.name)];
        }

        /// <summary>
        /// Проверяет, относится ли сборка к системным.
        /// </summary>
        private static bool IsSystemAssembly(string name)
        {
            return !string.IsNullOrEmpty(name) && (name.StartsWith("System.") || name.StartsWith("Microsoft.") || name.IndexOf("mscorlib", StringComparison.OrdinalIgnoreCase) >= 0);
        }

    }

}