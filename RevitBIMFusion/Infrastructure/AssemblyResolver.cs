using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.UI;
using NLog;

namespace RevitBoost.Infrastructure;

/// <summary>
/// Обрабатывает автоматическое разрешение зависимостей сборок для плагина Revit.
/// Реализует механизм поиска и загрузки DLL из указанных каталогов с кешированием и проверкой безопасности.
/// </summary>
public sealed class AssemblyResolver : IDisposable
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();
    private static readonly Lazy<AssemblyResolver> LazyInstance = new(() => new AssemblyResolver());
    
    private readonly List<string> _searchPaths;
    private readonly Dictionary<string, Assembly?> _assemblyCache;
    private readonly HashSet<string> _loadedAssemblies;
    private readonly HashSet<string> _failedAssemblies;
    private readonly Dictionary<string, string> _failureReasons;
    private readonly string _pluginDirectory;
    private bool _disposed;
    private bool _showErrorDialogs = true;

    /// <summary>
    /// Получает единственный экземпляр AssemblyResolver (Singleton).
    /// </summary>
    public static AssemblyResolver Instance => LazyInstance.Value;

    private AssemblyResolver()
    {
        _searchPaths = new List<string>();
        _assemblyCache = new Dictionary<string, Assembly?>(StringComparer.OrdinalIgnoreCase);
        _loadedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _failedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _failureReasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Определяем основной каталог плагина
        _pluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                          ?? AppDomain.CurrentDomain.BaseDirectory;

        InitializeSearchPaths();
        Logger.Info("AssemblyResolver инициализирован. Основной каталог: {0}", _pluginDirectory);
    }

    /// <summary>
    /// Инициализирует пути поиска для зависимостей.
    /// </summary>
    private void InitializeSearchPaths()
    {
        // Добавляем основной каталог плагина
        AddSearchPath(_pluginDirectory);

        // Добавляем стандартные подкаталоги для зависимостей
        var standardSubdirectories = new[] { "lib", "dependencies", "bin", "Libraries" };
        foreach (var subdir in standardSubdirectories)
        {
            var path = Path.Combine(_pluginDirectory, subdir);
            if (Directory.Exists(path))
            {
                AddSearchPath(path);
            }
        }

        // Добавляем BaseDirectory приложения
        if (_pluginDirectory != AppDomain.CurrentDomain.BaseDirectory)
        {
            AddSearchPath(AppDomain.CurrentDomain.BaseDirectory);
        }
    }

    /// <summary>
    /// Добавляет путь в список путей поиска зависимостей.
    /// </summary>
    /// <param name="path">Путь к каталогу.</param>
    public void AddSearchPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            Logger.Warn("Попытка добавить несуществующий путь: {0}", path);
            return;
        }

        if (!_searchPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            _searchPaths.Add(path);
            Logger.Debug("Добавлен путь поиска: {0}", path);
        }
    }

    /// <summary>
    /// Регистрирует обработчик событий разрешения сборок.
    /// Должен вызываться при запуске приложения.
    /// </summary>
    public void Register()
    {
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        Logger.Info("Обработчик AssemblyResolve зарегистрирован");
    }

    /// <summary>
    /// Устанавливает, показывать ли диалоги ошибок при неудачной загрузке сборок.
    /// </summary>
    /// <param name="show">True для показа диалогов, False для отключения.</param>
    public void SetShowErrorDialogs(bool show)
    {
        _showErrorDialogs = show;
        Logger.Debug("Показ диалогов ошибок: {0}", show);
    }

    /// <summary>
    /// Отменяет регистрацию обработчика событий разрешения сборок.
    /// </summary>
    public void Unregister()
    {
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
        Logger.Info("Обработчик AssemblyResolve отменён");
    }

    /// <summary>
    /// Обработчик события разрешения сборки.
    /// </summary>
    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        try
        {
            return ResolveAssembly(new AssemblyName(args.Name));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при разрешении сборки: {0}", args.Name);
            return null;
        }
    }

    private Assembly? ResolveAssembly(AssemblyName assemblyName)
    {
        var simpleName = assemblyName.Name;

        if (string.IsNullOrEmpty(simpleName))
        {
            Logger.Warn("Получено пустое имя сборки при разрешении");
            return null;
        }

        Logger.Debug("Попытка разрешить сборку: {0}", assemblyName.FullName);

        // 1. Проверка кеша
        if (_assemblyCache.TryGetValue(simpleName, out var cachedAssembly))
        {
            Logger.Debug("Сборка найдена в кеше: {0}", simpleName);
            return cachedAssembly;
        }

        // 2. Проверка уже загруженных сборок в домене
        var loadedAssembly = GetLoadedAssembly(assemblyName);
        if (loadedAssembly != null)
        {
            Logger.Debug("Сборка уже загружена в AppDomain: {0}", simpleName);
            _assemblyCache[simpleName] = loadedAssembly;
            return loadedAssembly;
        }

        // 3. Поиск и загрузка сборки
        var assembly = SearchAndLoadAssembly(assemblyName);

        // 4. Кеширование результата и обработка неудачи
        _assemblyCache[simpleName] = assembly;

        if (assembly != null)
        {
            _loadedAssemblies.Add(simpleName);
            Logger.Info("Сборка успешно загружена: {0} из {1}", simpleName, assembly.Location);
        }
        else
        {
            HandleAssemblyLoadFailure(assemblyName, assemblyName.FullName);
        }

        return assembly;
    }

    /// <summary>
    /// Ищет и загружает сборку из путей поиска.
    /// </summary>
    private Assembly? SearchAndLoadAssembly(AssemblyName assemblyName)
    {
        var simpleName = assemblyName.Name;
        if (string.IsNullOrEmpty(simpleName))
        {
            return null;
        }

        var possibleFileNames = new[]
        {
            $"{simpleName}.dll",
            $"{simpleName}.exe"
        };

        foreach (var searchPath in _searchPaths)
        {
            foreach (var fileName in possibleFileNames)
            {
                var assemblyPath = Path.Combine(searchPath, fileName);

                if (File.Exists(assemblyPath))
                {
                    try
                    {
                        // Проверяем версию, если указана
                        if (!IsVersionCompatible(assemblyPath, assemblyName))
                        {
                            Logger.Debug("Версия сборки не совместима: {0}", assemblyPath);
                            continue;
                        }

                        // Проверяем цифровую подпись (опционально)
                        if (!ValidateAssemblySignature(assemblyPath))
                        {
                            Logger.Warn("Сборка не прошла проверку подписи: {0}", assemblyPath);
                            // Можно продолжить загрузку или пропустить в зависимости от политики безопасности
                        }

                        // Загружаем сборку
                        Logger.Debug("Загрузка сборки из: {0}", assemblyPath);
                        var assembly = Assembly.LoadFrom(assemblyPath);
                        return assembly;
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "Ошибка при загрузке сборки из {0}", assemblyPath);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Проверяет совместимость версии сборки.
    /// </summary>
    private bool IsVersionCompatible(string assemblyPath, AssemblyName requestedName)
    {
        try
        {
            if (requestedName.Version == null)
            {
                // Версия не указана - принимаем любую версию
                return true;
            }

            var foundName = AssemblyName.GetAssemblyName(assemblyPath);

            // Проверяем основную и минорную версию (Major.Minor)
            // Патч и билд версии можем игнорировать для большей гибкости
            return foundName.Version != null &&
                   foundName.Version.Major == requestedName.Version.Major &&
                   foundName.Version.Minor >= requestedName.Version.Minor;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при проверке версии сборки: {0}", assemblyPath);
            return false;
        }
    }

    /// <summary>
    /// Проверяет цифровую подпись сборки (опционально).
    /// </summary>
    private bool ValidateAssemblySignature(string assemblyPath)
    {
        try
        {
            // Проверяем, что файл существует
            if (!File.Exists(assemblyPath))
            {
                return false;
            }

            // Для повышенной безопасости можно добавить проверку цифровой подписи
            // Здесь базовая проверка - можно расширить по необходимости
            var name = AssemblyName.GetAssemblyName(assemblyPath);
            var publicKeyToken = name.GetPublicKeyToken();

            // Если сборка не подписана, но это допустимо в вашей политике
            // можете вернуть true
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при проверке подписи сборки: {0}", assemblyPath);
            return false;
        }
    }

    /// <summary>
    /// Проверяет, загружена ли уже сборка в текущий AppDomain.
    /// </summary>
    private Assembly? GetLoadedAssembly(AssemblyName assemblyName)
    {
        var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();

        return loadedAssemblies.FirstOrDefault(a =>
        {
            var name = a.GetName();
            return string.Equals(name.Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>
    /// Получает список всех загруженных через resolver сборок.
    /// </summary>
    public IReadOnlyCollection<string> GetLoadedAssemblies()
    {
        return _loadedAssemblies.ToList().AsReadOnly();
    }

    /// <summary>
    /// Получает список всех неудачно загруженных сборок.
    /// </summary>
    public IReadOnlyCollection<string> GetFailedAssemblies()
    {
        return _failedAssemblies.ToList().AsReadOnly();
    }

    /// <summary>
    /// Получает причину неудачной загрузки сборки.
    /// </summary>
    /// <param name="assemblyName">Имя сборки.</param>
    /// <returns>Причина неудачи или null, если причина не зарегистрирована.</returns>
    public string? GetFailureReason(string assemblyName)
    {
        return _failureReasons.TryGetValue(assemblyName, out var reason) ? reason : null;
    }

    /// <summary>
    /// Очищает кеш загруженных сборок.
    /// </summary>
    public void ClearCache()
    {
        _assemblyCache.Clear();
        Logger.Info("Кеш сборок очищен");
    }

    /// <summary>
    /// Обрабатывает неудачную загрузку сборки.
    /// </summary>
    private void HandleAssemblyLoadFailure(AssemblyName assemblyName, string fullName)
    {
        var simpleName = assemblyName.Name;
        if (string.IsNullOrEmpty(simpleName))
        {
            return;
        }

        // Регистрируем неудачу
        _failedAssemblies.Add(simpleName);

        // Формируем сообщение об ошибке
        var errorMessage = BuildFailureMessage(assemblyName, fullName);
        _failureReasons[simpleName] = errorMessage;

        Logger.Error("Не удалось загрузить сборку: {0}", fullName);
        Logger.Error("Причина: {0}", errorMessage);

        // Показываем диалог с ошибкой, если включено
        if (_showErrorDialogs)
        {
            ShowErrorDialog(simpleName, errorMessage);
        }
    }

    /// <summary>
    /// Формирует детальное сообщение об ошибке загрузки сборки.
    /// </summary>
    private string BuildFailureMessage(AssemblyName assemblyName, string fullName)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Не удалось найти или загрузить зависимость: {assemblyName.Name}");

        if (assemblyName.Version != null)
        {
            sb.AppendLine($"Требуемая версия: {assemblyName.Version}");
        }

        sb.AppendLine();
        sb.AppendLine("Пути поиска:");
        foreach (var path in _searchPaths)
        {
            sb.AppendLine($"  - {path}");
        }

        sb.AppendLine();
        sb.AppendLine("Возможные решения:");
        sb.AppendLine("1. Убедитесь, что DLL присутствует в одном из путей поиска");
        sb.AppendLine("2. Проверьте, что версия DLL совместима с требуемой");
        sb.AppendLine("3. Восстановите NuGet пакеты: dotnet restore");
        sb.AppendLine("4. Проверьте логи в %LocalAppData%\\RevitBoost\\Logs\\");

        return sb.ToString();
    }

    /// <summary>
    /// Показывает диалог с ошибкой пользователю.
    /// </summary>
    private void ShowErrorDialog(string assemblyName, string errorMessage)
    {
        try
        {
            var dialog = new TaskDialog("Ошибка загрузки зависимости")
            {
                MainInstruction = $"Не удалось загрузить зависимость: {assemblyName}",
                MainContent = "RevitBoost не может продолжить работу без этой зависимости.",
                ExpandedContent = errorMessage,
                CommonButtons = TaskDialogCommonButtons.Close,
                MainIcon = TaskDialogIcon.TaskDialogIconError,
                AllowCancellation = true
            };

            dialog.Show();
        }
        catch (Exception ex)
        {
            // Если не удалось показать диалог (например, в консольном режиме),
            // просто логируем ошибку
            Logger.Error(ex, "Не удалось показать диалог ошибки для сборки: {0}", assemblyName);
        }
    }

    /// <summary>
    /// Освобождает ресурсы.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Unregister();
        _assemblyCache.Clear();
        _loadedAssemblies.Clear();
        _failedAssemblies.Clear();
        _failureReasons.Clear();
        _searchPaths.Clear();

        _disposed = true;
        Logger.Info("AssemblyResolver освобождён");
    }
}
