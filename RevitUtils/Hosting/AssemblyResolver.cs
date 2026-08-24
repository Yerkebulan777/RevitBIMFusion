using System.Diagnostics;
using System.Reflection;

namespace RevitUtils.Hosting;

/// <summary>
/// Разрешает сборки рядом с add-in (Revit LoadFrom-контекст не ищет зависимости в папке add-in).
/// Также разруливает конфликты версий Microsoft.Extensions.* с другими add-in'ами.
/// </summary>
public static class AssemblyResolver
{
    private const string DiagnosticSourceAssemblyName = "System.Diagnostics.DiagnosticSource";
    private const string BclAsyncInterfacesAssemblyName = "Microsoft.Bcl.AsyncInterfaces";
    private const string DiAbstractionsAssemblyName = "Microsoft.Extensions.DependencyInjection.Abstractions";
    private const string LoggingAssemblyName = "Microsoft.Extensions.Logging";
    private const string LoggingAbstractionsAssemblyName = "Microsoft.Extensions.Logging.Abstractions";
    private const string UnsafeAssemblyName = "System.Runtime.CompilerServices.Unsafe";
    private const string MemoryAssemblyName = "System.Memory";
    private const string BuffersAssemblyName = "System.Buffers";


    private static readonly string[] _knownProblemAssemblies =
    [
        DiagnosticSourceAssemblyName,
        BclAsyncInterfacesAssemblyName,
        DiAbstractionsAssemblyName,
        LoggingAssemblyName,
        LoggingAbstractionsAssemblyName,
        UnsafeAssemblyName,
        MemoryAssemblyName,
        BuffersAssemblyName,
    ];

    private static int _installed;

    /// <summary>Регистрирует резолвер сборок. Идемпотентно.</summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        ForceLoadProblematicAssemblies();
    }

    private static void ForceLoadProblematicAssemblies()
    {
        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return;
        }

        // Ранняя загрузка повышает шанс привязки CLR к нашей версии сборки.
        foreach (string name in _knownProblemAssemblies)
        {
            try
            {
                if (FindLoadedAssembly(name) is not null)
                {
                    continue;
                }

                if (TryLoadFromAddinDirectory(addinDir, name, preferNewest: true) is null)
                {
                    WriteDiagnostic($"{name} not found next to add-in, skip preload");
                }
            }
            catch (Exception ex)
            {
                WriteDiagnostic($"Failed to preload {name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Проверяет, что зависимости сборок add-in лежат рядом. Возвращает имена ненайденных
    /// (пустой список = деплой целый).
    /// </summary>
    /// <remarks>
    /// WHY: неполный деплой (отсутствующий itextsharp.dll) всплывал только в момент
    /// использования — PDF merge падал FileNotFoundException после минут печати. Здесь дыра
    /// обнаруживается на старте.
    /// Проверяем ссылки только неподписанных сборок — это наши модули и Nice3point.*.
    /// Внутрь сторонних подписанных пакетов не заходим намеренно: itextsharp (net40) ссылается
    /// на itext.commons и System.Drawing, которых в деплое нет никогда, а merge работает —
    /// это неиспользуемые кодовые пути, а не дефект установки.
    /// Неподписанные DLL, которых ещё нет в домене, грузим через LoadFrom: иначе CLR отложит
    /// их до первой команды, и дыра в деплое всплывёт слишком поздно. Уже загруженные
    /// (хост, preload Microsoft.Extensions.*) повторно не трогаем.
    /// </remarks>
    public static IReadOnlyList<string> FindMissingDependencies()
    {
        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return [];
        }

        string[] files = Directory.GetFiles(addinDir, "*.dll", SearchOption.TopDirectoryOnly);
        HashSet<string> present = new(files.Length, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            _ = present.Add(Path.GetFileNameWithoutExtension(file));
        }

        Dictionary<string, Assembly> loaded = SnapshotLoadedAssemblies();
        SortedSet<string> missing = new(StringComparer.OrdinalIgnoreCase);

        foreach (string path in files)
        {
            string fileStem = Path.GetFileNameWithoutExtension(path);
            Assembly? assembly = loaded.TryGetValue(fileStem, out Assembly? cached) ? cached : null;
            AssemblyName name;
            if (assembly is not null)
            {
                name = assembly.GetName();
            }
            else
            {
                try
                {
                    name = AssemblyName.GetAssemblyName(path);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    // Нечитаемый манифест = обрезанный при копировании файл. Нативных DLL в деплое
                    // нет ни на одной версии Revit — если появятся, отсеивать их здесь по имени.
                    _ = missing.Add(fileStem);
                    continue;
                }
            }

            if (name.GetPublicKeyToken() is not { Length: 0 })
            {
                continue; // Сторонний подписанный пакет — его внутренние ссылки не наша забота.
            }

            if (name.Name is null)
            {
                continue;
            }

            if (assembly is null)
            {
                assembly = Assembly.LoadFrom(path);
                loaded[name.Name] = assembly;
            }

            foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is not null
                    && !IsHostProvided(reference.Name)
                    && !present.Contains(reference.Name))
                {
                    _ = missing.Add(reference.Name);
                }
            }
        }

        return [.. missing];
    }

    /// <summary>BCL и сборки Revit — их поставляет хост, в деплое add-in их нет и быть не должно.</summary>
    private static bool IsHostProvided(string name)
    {
        // Префиксы только с точкой — иначе свой модуль вида SystemUtils молча выпал бы из проверки.
        // RevitAPI/UIFramework без точки намеренно: RevitAPIUI, UIFrameworkServices.
        return name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("RevitAPI", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("UIFramework", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AdWindows", StringComparison.OrdinalIgnoreCase)
            || name is "System" or "mscorlib" or "netstandard" or "WindowsBase" or "Accessibility";
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        var requested = new AssemblyName(args.Name);
        if (requested.Name is null
            || requested.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return null;
        }

        // WHY: Revit загружает add-in через LoadFrom — зависимости (itextsharp, BouncyCastle, …)
        // не резолвятся из папки add-in без AssemblyResolve. Без этого PDF merge падает
        // FileNotFoundException на itextsharp при живом DrawingExportModule.dll рядом.
        bool preferNewest = Array.IndexOf(_knownProblemAssemblies, requested.Name) >= 0;
        return TryLoadFromAddinDirectory(addinDir, requested.Name, preferNewest);
    }

    private static Assembly? TryLoadFromAddinDirectory(string addinDir, string assemblyName, bool preferNewest)
    {
        string? bestPath = preferNewest
            ? FindNewestAssemblyPath(addinDir, assemblyName)
            : Path.Combine(addinDir, $"{assemblyName}.dll");

        if (bestPath is null || !File.Exists(bestPath))
        {
            return null;
        }

        try
        {
            var assembly = Assembly.LoadFrom(bestPath);
            WriteDiagnostic($"Resolved {assemblyName} to {bestPath} (Version: {assembly.GetName().Version})");
            return assembly;
        }
        catch (Exception ex)
        {
            WriteDiagnostic($"Failed to load {assemblyName} from {bestPath}: {ex.Message}");
            return null;
        }
    }

    private static string? FindNewestAssemblyPath(string addinDir, string assemblyName)
    {
        string[] candidates = Directory.GetFiles(addinDir, $"{assemblyName}.dll", SearchOption.TopDirectoryOnly);
        if (candidates.Length <= 1)
        {
            return candidates.Length == 0 ? null : candidates[0];
        }

        string? bestPath = null;
        Version? bestVersion = null;

        foreach (string candidate in candidates)
        {
            try
            {
                var nameInfo = AssemblyName.GetAssemblyName(candidate);
                if (bestVersion is null || nameInfo.Version > bestVersion)
                {
                    bestVersion = nameInfo.Version;
                    bestPath = candidate;
                }
            }
            catch
            {
                // Повреждённый файл пропускаем.
            }
        }

        return bestPath;
    }

    private static Dictionary<string, Assembly> SnapshotLoadedAssemblies()
    {
        Dictionary<string, Assembly> loaded = new(StringComparer.OrdinalIgnoreCase);
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                string? name = assembly.GetName().Name;
                if (name is not null)
                {
                    loaded[name] = assembly;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Повреждённую сборку пропускаем.
            }
        }

        return loaded;
    }

    [Conditional("DEBUG")]
    private static void WriteDiagnostic(string message)
    {
        // WHY: трассировка резолва до инициализации логгера; в Release вызов (и интерполяция)
        // вырезается компилятором — иначе WriteLine на каждый AssemblyResolve тормозит старт.
        Console.WriteLine("[RevitBIMFusion] " + message);
    }

    private static Assembly? FindLoadedAssembly(string name)
    {
        foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (string.Equals(a.GetName().Name, name, StringComparison.Ordinal))
                {
                    return a;
                }
            }
            catch
            {
                // Повреждённую сборку пропускаем.
            }
        }

        return null;
    }
}
