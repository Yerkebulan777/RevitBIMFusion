using System.Runtime.InteropServices;

namespace CommonUtils.Helpers;

/// <summary>Логическое сравнение строк «как в Проводнике Windows»: цифры — по числовому значению
/// («АР-2» < «АР-10»), буквы — по локали пользователя без учёта регистра.</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    private NaturalStringComparer()
    {
    }

    public int Compare(string? x, string? y) =>
        // Null-семантика Comparer<T>.Default: null меньше любого значения.
        x is null ? y is null ? 0 : -1 : y is null ? 1 : StrCmpLogicalW(x, y);

    // Только Windows: shlwapi.dll есть в любой поддерживаемой ОС (Revit работает только на Windows).
    // В net8-тесты файл не линковать — на Linux-раннере вызов упадёт DllNotFoundException.
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);
}
