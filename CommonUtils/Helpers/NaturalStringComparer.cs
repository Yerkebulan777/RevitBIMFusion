using System.Globalization;
using System.Runtime.InteropServices;

namespace CommonUtils.Helpers;

/// <summary>Логическое сравнение строк «как в Проводнике Windows»: цифры — по числовому значению
/// («АР-2» < «АР-10»), буквы — по локали пользователя без учёта регистра.</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    private static readonly NaturalStringComparer _instance = new();
    public static NaturalStringComparer Instance => _instance;

    private NaturalStringComparer()
    {
        // Приватный конструктор, чтобы нельзя было создать экземпляр извне.
    }

    // Revit работает только на Windows — там сравнивает shlwapi, как Проводник. Вне Windows (тесты на Linux) — CompareLogical.
    private static readonly bool _isWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;

    public int Compare(string? x, string? y) =>
        // Null-семантика Comparer<T>.Default: null меньше любого значения.
        x is null ? y is null ? 0 : -1 : y is null ? 1 : _isWindows ? StrCmpLogicalW(x, y) : CompareLogical(x, y);

    // Тот же порядок без shlwapi: строка делится на куски из цифр и из прочих символов.
    // Цифры — по числовому значению (ведущие нули не важны), прочее — по текущей локали без учёта регистра.
    private static int CompareLogical(string x, string y)
    {
        int i = 0;
        int j = 0;
        while (i < x.Length && j < y.Length)
        {
            bool digits = IsDigit(x[i]) && IsDigit(y[j]);
            int endX = RunEnd(x, i, digits);
            int endY = RunEnd(y, j, digits);
            string left = x.Substring(i, endX - i);
            string right = y.Substring(j, endY - j);
            int comparison = digits
                ? CompareNumbers(left, right)
                : string.Compare(left, right, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
            if (comparison != 0)
            {
                return Math.Sign(comparison);
            }

            i = endX;
            j = endY;
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private static int RunEnd(string text, int start, bool digits)
    {
        int end = start;
        while (end < text.Length && IsDigit(text[end]) == digits)
        {
            end++;
        }

        return end;
    }

    // Без ведущих нулей: короче — меньше, равной длины — по цифрам.
    private static int CompareNumbers(string left, string right)
    {
        string a = left.TrimStart('0');
        string b = right.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }

    // shlwapi.dll есть в любой поддерживаемой Windows; вне Windows не вызывается.
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);
}
