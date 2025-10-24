using NLog;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion.Helpers;

public static class AssemblyLoadHelper
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// Пытается загрузить сборку по имени с использованием AssemblyResolver.
    /// </summary>
    public static Assembly? TryLoadAssembly(string assemblyName)
    {
        try
        {
            Assembly assembly = Assembly.Load(assemblyName);
            Logger.Info("Сборка успешно загружена: {0}", assemblyName);
            return assembly;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Не удалось загрузить сборку: {0}", assemblyName);
            return null;
        }
    }

    /// <summary>
    /// Пытается загрузить сборку из файла с использованием полного пути.
    /// </summary>
    public static Assembly? TryLoadAssemblyFrom(string assemblyPath)
    {
        try
        {
            if (!File.Exists(assemblyPath))
            {
                Logger.Warn("Файл сборки не найден: {0}", assemblyPath);
                return null;
            }

            Logger.Debug("Попытка загрузки сборки из файла: {0}", assemblyPath);
            Assembly assembly = Assembly.LoadFrom(assemblyPath);
            Logger.Info("Сборка успешно загружена из файла: {0}", assemblyPath);
            return assembly;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Не удалось загрузить сборку из файла: {0}", assemblyPath);
            return null;
        }
    }

    /// <summary>
    /// Предзагружает критические зависимости при запуске приложения.
    /// Это помогает избежать проблем с отложенной загрузкой.
    /// </summary>
    public static void PreloadCriticalDependencies()
    {
        Logger.Info("Предзагрузка критических зависимостей...");

        // Список критических зависимостей, которые нужно загрузить заранее
        string[] criticalAssemblies =
        [
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.DependencyInjection",
            "CommunityToolkit.Mvvm",
            "Newtonsoft.Json",
            "NLog",
        ];

        int loadedCount = 0;
        int failedCount = 0;

        foreach (string? assemblyName in criticalAssemblies)
        {
            try
            {
                Assembly assembly = Assembly.Load(assemblyName);
                if (assembly != null)
                {
                    Logger.Debug("Критическая сборка предзагружена: {0}", assemblyName);
                    loadedCount++;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Не удалось предзагрузить критическую сборку: {0}", assemblyName);
                failedCount++;
            }
        }

        Logger.Info("Предзагрузка завершена. Загружено: {0}, Не удалось: {1}", loadedCount, failedCount);
    }

    /// <summary>
    /// Получает версию указанной сборки.
    /// </summary>
    /// <param name="assemblyName">Имя сборки.</param>
    /// <returns>Версия сборки или null, если не удалось получить.</returns>
    public static Version? GetAssemblyVersion(string assemblyName)
    {
        try
        {
            Assembly assembly = Assembly.Load(assemblyName);
            return assembly.GetName().Version;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Не удалось получить версию сборки: {0}", assemblyName);
            return null;
        }
    }

    /// <summary>
    /// Проверяет, загружена ли указанная сборка в текущий AppDomain.
    /// </summary>
    /// <param name="assemblyName">Имя сборки для проверки.</param>
    /// <returns>True, если сборка загружена, иначе false.</returns>
    public static bool IsAssemblyLoaded(string assemblyName)
    {
        try
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (Assembly? assembly in assemblies)
            {
                if (assembly.GetName().Name?.Equals(assemblyName, StringComparison.OrdinalIgnoreCase) == true)
                {
                    return true;
                }
            }
            return false;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при проверке загрузки сборки: {0}", assemblyName);
            return false;
        }
    }

    /// <summary>
    /// Выводит информацию обо всех загруженных сборках в лог.
    /// Полезно для диагностики проблем с зависимостями.
    /// </summary>
    public static void LogLoadedAssemblies()
    {
        try
        {
            Logger.Info("Вывод списка всех загруженных сборок...");
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();

            foreach (Assembly? assembly in assemblies)
            {
                AssemblyName name = assembly.GetName();
                Logger.Debug("  - {0}, Version={1}, Location={2}",
                 name.Name,
               name.Version,
               assembly.IsDynamic ? "<dynamic>" : assembly.Location);
            }

            Logger.Info("Всего загружено сборок: {0}", assemblies.Length);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при выводе списка загруженных сборок");
        }
    }

    /// <summary>
    /// Добавляет пользовательский путь поиска в AssemblyResolver.
    /// </summary>
    /// <param name="path">Путь к каталогу с зависимостями.</param>
    [Obsolete("Метод больше не требуется. AssemblyResolver автоматически ищет в стандартных директориях.")]
    public static void AddSearchPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                Logger.Warn("Попытка добавить пустой путь поиска");
                return;
            }

            if (!Directory.Exists(path))
            {
                Logger.Warn("Попытка добавить несуществующий путь: {0}", path);
                return;
            }

            Logger.Info("Пользовательский путь больше не поддерживается: {0}", path);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при попытке добавить путь: {0}", path);
        }
    }

    /// <summary>
    /// Получает список всех сборок, которые не удалось загрузить.
    /// </summary>
    /// <returns>Коллекция имен неудачно загруженных сборок.</returns>
    public static IReadOnlyCollection<string> GetFailedAssemblies()
    {
        try
        {
            Infrastructure.AssemblyResolver resolver = Infrastructure.AssemblyResolver.Instance;
            return resolver.GetFailedAssemblies();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при получении списка неудачных загрузок");
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Устанавливает, показывать ли диалоги ошибок при неудачной загрузке сборок.
    /// </summary>
    /// <param name="show">True для показа диалогов, False для отключения.</param>
    public static void SetShowErrorDialogs(bool show)
    {
        try
        {
            Infrastructure.AssemblyResolver resolver = Infrastructure.AssemblyResolver.Instance;
            resolver.SetShowErrorDialogs(show);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при установке флага показа диалогов");
        }
    }
}
