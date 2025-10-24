using Autodesk.Revit.UI;
using NLog;
using System.IO;
using System.Reflection;
using System.Text;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Разрешает зависимости сборок для плагина Revit.
/// Ищет и загружает DLL из указанных каталогов с кешированием.
/// </summary>
public sealed class AssemblyResolver : IDisposable
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private static readonly Lazy<AssemblyResolver> LazyInstance = new(() => new AssemblyResolver());

    private readonly HashSet<string> _failedAssemblies;
    private readonly Dictionary<string, Assembly?> _assemblyCache;

    private readonly string _pluginDirectory;
    private bool _showErrorDialogs = true;
    private bool _disposed;

    public static AssemblyResolver Instance => LazyInstance.Value;

    private AssemblyResolver()
    {
        _pluginDirectory = AppDomain.CurrentDomain.BaseDirectory;
        _failedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _assemblyCache = new Dictionary<string, Assembly?>(StringComparer.OrdinalIgnoreCase);
        Logger.Info("AssemblyResolver инициализирован. Каталог: {0}", _pluginDirectory);
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    public void SetShowErrorDialogs(bool show)
    {
        _showErrorDialogs = show;
    }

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

        if (string.IsNullOrEmpty(simpleName))
        {
            return null;
        }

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

    private Assembly? FindLoadedAssembly(string simpleName, Version? requestedVersion)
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


    private bool IsVersionCompatible(Version? loaded, Version? requested)
    {
        return requested == null || (loaded != null && loaded.Major == requested.Major && loaded.Minor >= requested.Minor);
    }

    private Assembly? SearchAndLoadAssembly(AssemblyName assemblyName)
    {
        string? simpleName = assemblyName.Name;

        if (string.IsNullOrEmpty(simpleName))
        {
            return null;
        }

        foreach (string searchDirectory in GetSearchDirectories())
        {
            foreach (string fileName in new[] { $"{simpleName}.dll", $"{simpleName}.exe" })
            {
                string assemblyPath = Path.Combine(searchDirectory, fileName);

                if (File.Exists(assemblyPath) && TryLoadAssembly(assemblyPath, assemblyName, out Assembly? assembly))
                {
                    return assembly;
                }
            }
        }

        return null;
    }

    private IEnumerable<string> GetSearchDirectories()
    {
        List<string> directories = [];

        // Основной каталог плагина
        if (Directory.Exists(_pluginDirectory))
        {
            directories.Add(_pluginDirectory);
        }

        // Поддиректории
        foreach (string subdir in new[] { "lib", "dependencies", "bin", "Libraries" })
        {
            string path = Path.Combine(_pluginDirectory, subdir);

            if (Directory.Exists(path))
            {
                directories.Add(path);
            }
        }

        // Базовый каталог AppDomain, если он отличается
        string basePath = AppDomain.CurrentDomain.BaseDirectory;
        if (_pluginDirectory != basePath && Directory.Exists(basePath))
        {
            directories.Add(basePath);
        }

        return directories;
    }

    private bool TryLoadAssembly(string assemblyPath, AssemblyName requested, out Assembly? assembly)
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
        if (string.IsNullOrEmpty(simpleName))
        {
            return;
        }

        _ = _failedAssemblies.Add(simpleName);

        string errorMessage = BuildErrorMessage(assemblyName);

        Logger.Error("Не загружена сборка: {0}", assemblyName.FullName);

        if (_showErrorDialogs)
        {
            ShowErrorDialog(simpleName, errorMessage);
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

        _ = sb.AppendLine().AppendLine("Пути поиска:");
        foreach (string path in GetSearchDirectories())
        {
            _ = sb.AppendLine($"  - {path}");
        }

        _ = sb.AppendLine().AppendLine("Решения:")
              .AppendLine("1. Проверьте наличие DLL в путях поиска")
              .AppendLine("2. Убедитесь в совместимости версий")
              .AppendLine("3. Запустите: dotnet restore");

        return sb.ToString();
    }

    private void ShowErrorDialog(string assemblyName, string message)
    {
        try
        {
            TaskDialog dialog = new("Ошибка загрузки зависимости")
            {
                MainInstruction = $"Не найдена: {assemblyName}",
                MainContent = "RevitBoost не может продолжить работу.",
                ExpandedContent = message,
                CommonButtons = TaskDialogCommonButtons.Close,
                MainIcon = TaskDialogIcon.TaskDialogIconError
            };

            _ = dialog.Show();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка диалога: {0}", assemblyName);
        }
    }

    public IReadOnlyCollection<string> GetFailedAssemblies()
    {
        return _failedAssemblies.Count == 0 ? Array.Empty<string>() : _failedAssemblies.ToList().AsReadOnly();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _assemblyCache.Clear();
        _failedAssemblies.Clear();
        Logger.Info("AssemblyResolver освобождён");
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
    }
}
