#nullable enable

using NLog;
using RevitBIMFusion.Infrastructure;
using System.IO;
using System.Reflection;

namespace RevitBoost.Infrastructure;

/// <summary>
/// Вспомогательный класс для загрузки сборок с дополнительной обработкой.
/// Предоставляет удобные методы для программной загрузки зависимостей.
/// </summary>
public static class AssemblyLoadHelper
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// Пытается загрузить сборку по имени с использованием AssemblyResolver.
    /// </summary>
    /// <param name="assemblyName">Имя сборки (например, "System.Text.Json").</param>
    /// <returns>Загруженная сборка или null, если загрузка не удалась.</returns>
    public static Assembly? TryLoadAssembly(string assemblyName)
    {
        try
        {
            Logger.Debug("Попытка загрузки сборки: {0}", assemblyName);
            var assembly = Assembly.Load(assemblyName);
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
    /// <param name="assemblyPath">Полный путь к файлу сборки.</param>
    /// <returns>Загруженная сборка или null, если загрузка не удалась.</returns>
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
            var assembly = Assembly.LoadFrom(assemblyPath);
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
        var criticalAssemblies = new[]
        {
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.DependencyInjection",
            "Newtonsoft.Json",
            "NLog",
            "CommunityToolkit.Mvvm"
        };

        int loadedCount = 0;
        int failedCount = 0;

        foreach (var assemblyName in criticalAssemblies)
        {
            try
            {
                var assembly = Assembly.Load(assemblyName);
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
            var assembly = Assembly.Load(assemblyName);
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
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var assembly in assemblies)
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
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();

            foreach (var assembly in assemblies)
            {
                var name = assembly.GetName();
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

            var resolver = AssemblyResolver.Instance;
            resolver.AddSearchPath(path);
            Logger.Info("Добавлен пользовательский путь поиска: {0}", path);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при добавлении пути поиска: {0}", path);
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
            var resolver = AssemblyResolver.Instance;
            return resolver.GetFailedAssemblies();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при получении списка неудачных загрузок");
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Получает причину неудачной загрузки указанной сборки.
    /// </summary>
    /// <param name="assemblyName">Имя сборки.</param>
    /// <returns>Описание причины неудачи или null, если информация отсутствует.</returns>
    public static string? GetFailureReason(string assemblyName)
    {
        try
        {
            var resolver = AssemblyResolver.Instance;
            return resolver.GetFailureReason(assemblyName);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при получении причины неудачи для сборки: {0}", assemblyName);
            return null;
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
            var resolver = AssemblyResolver.Instance;
            resolver.SetShowErrorDialogs(show);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Ошибка при установке флага показа диалогов");
        }
    }
}
