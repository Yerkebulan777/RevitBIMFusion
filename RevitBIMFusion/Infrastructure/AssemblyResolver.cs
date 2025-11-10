using NLog;
using RevitUtils;
using RevitUtils.RevitHelpers;
using System.IO;
using System.Reflection;
using System.Text;

namespace RevitBIMFusion.Infrastructure;

public sealed class AssemblyResolver : IDisposable
{
    private static readonly Lazy<AssemblyResolver> LazyInstance = new(() => new AssemblyResolver());
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private readonly Dictionary<string, Assembly?> _assemblyCache;

    private readonly string _pluginDirectory;
    private bool _disposed;

    private AssemblyResolver()
    {
        _pluginDirectory = AppDomain.CurrentDomain.BaseDirectory;
        _assemblyCache = new Dictionary<string, Assembly?>(StringComparer.OrdinalIgnoreCase);
        Logger.Info("AssemblyResolver инициализирован. Каталог: {0}", _pluginDirectory);
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    public static AssemblyResolver Instance => LazyInstance.Value;

    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        try
        {
            return ResolveAssembly(new AssemblyName(args.Name));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка разрешения сборки: {0}", args.Name);
            return null;
        }
    }

    private Assembly? ResolveAssembly(AssemblyName assemblyName)
    {
        string? simpleName = assemblyName.Name;

        if (!string.IsNullOrEmpty(simpleName))
        {
            Logger.Debug("Разрешение сборки: {0}", assemblyName.FullName);

            // Проверяем кеш
            if (_assemblyCache.TryGetValue(simpleName, out Assembly? cached))
            {
                return cached;
            }

            // Ищем среди уже загруженных
            Assembly? loaded = FindLoadedAssembly(simpleName, assemblyName.Version);

            if (loaded != null)
            {
                _assemblyCache[simpleName] = loaded;
                return loaded;
            }

            // Ищем в директориях поиска
            Assembly? assembly = SearchAndLoadAssembly(assemblyName);

            _assemblyCache[simpleName] = assembly;

            if (assembly != null)
            {
                Logger.Info("Сборка загружена: {0}", simpleName);
            }
            else
            {
                HandleLoadFailure(assemblyName);
            }

            return assembly;
        }

        return null;
    }

    private static Assembly? FindLoadedAssembly(string simpleName, Version? requestedVersion)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            AssemblyName name = assembly.GetName();

            if (string.Equals(name.Name, simpleName, StringComparison.OrdinalIgnoreCase))
            {
                if (IsVersionCompatible(name.Version, requestedVersion))
                {
                    return assembly;
                }
            }
        }

        return null;
    }

    private static bool IsVersionCompatible(Version? loaded, Version? requested)
    {
        return requested == null || (loaded != null && loaded.Major == requested.Major && loaded.Minor >= requested.Minor);
    }

    private Assembly? SearchAndLoadAssembly(AssemblyName assemblyName)
    {
        string? simpleName = assemblyName.Name;

        if (!string.IsNullOrEmpty(simpleName))
        {
            // Рекурсивный поиск .dll и .exe файлов в директории плагина и ее подпапках
            foreach (string file in Directory.EnumerateFiles(_pluginDirectory, "*.dll", SearchOption.AllDirectories))
            {
                // Проверяем, соответствует ли имя файла искомой сборке
                string fileName = Path.GetFileNameWithoutExtension(file);

                if (string.Equals(fileName, simpleName, StringComparison.OrdinalIgnoreCase))
                {
                    if (TryLoadAssembly(file, assemblyName, out Assembly? assembly))
                    {
                        return assembly;
                    }
                }
            }
        }

        return null;
    }

    private static bool TryLoadAssembly(string assemblyPath, AssemblyName requested, out Assembly? assembly)
    {
        assembly = null;

        try
        {
            AssemblyName? fileAssembly = AssemblyName.GetAssemblyName(assemblyPath);

            if (fileAssembly?.Version != null && !IsVersionCompatible(fileAssembly.Version, requested.Version))
            {
                Logger.Debug("Версия не совместима: {0}", assemblyPath);
                return false;
            }

            Logger.Debug("Загрузка: {0}", assemblyPath);
            assembly = Assembly.LoadFrom(assemblyPath);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка загрузки: {0}", assemblyPath);
            return false;
        }
    }

    private void HandleLoadFailure(AssemblyName assemblyName)
    {
        string? simpleName = assemblyName.Name;

        if (!string.IsNullOrEmpty(simpleName))
        {
            string errorMessage = BuildErrorMessage(assemblyName);

            Logger.Error("Не загружена сборка: {0}", assemblyName.FullName);

            DialogHelper.ShowError(simpleName, errorMessage);
        }
    }

    private string BuildErrorMessage(AssemblyName assemblyName)
    {
        StringBuilder sb = new(256);

        _ = sb.AppendLine($"Не найдена сборка: {assemblyName.Name}");

        if (assemblyName.Version != null)
        {
            _ = sb.AppendLine($"Требуемая версия: {assemblyName.Version}");
        }

        _ = sb.AppendLine("\n Пути поиска: ");
        _ = sb.AppendLine($"  - {_pluginDirectory} (и все поддиректории)");

        return sb.ToString();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _assemblyCache.Clear();
        Logger.Info("AssemblyResolver освобождён");
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
    }



}
