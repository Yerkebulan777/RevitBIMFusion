using System.Runtime.InteropServices;

namespace CommonUtils.Helpers;

/// <summary>Логическое сравнение строк «как в проводнике Windows»: цифры — по числовому значению
/// («Лист-2» &lt; «Лист-10»), буквы — по локали пользователя без учёта регистра.</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    private static readonly NaturalStringComparer _instance = new();
    public static NaturalStringComparer Instance => _instance;

    private NaturalStringComparer()
    {
        // Приватный конструктор, чтобы нельзя было создать сторонний экземпляр.
    }

    public int Compare(string? x, string? y)
    {
        // Null-семантика Comparer<T>.Default: null меньше любого значения.
        if (x is null)
        {
            return y is null ? 0 : -1;
        }

        if (y is null)
        {
            return 1;
        }

        // Revit add-in — Windows-only; shlwapi совпадает с проводником.
        if (Environment.OSVersion.Platform != PlatformID.Win32NT)
        {
            throw new PlatformNotSupportedException("NaturalStringComparer requires Windows.");
        }

        return StrCmpLogicalW(x, y);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);
}
