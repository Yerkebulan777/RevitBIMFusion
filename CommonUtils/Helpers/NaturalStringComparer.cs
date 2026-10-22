using System.Runtime.InteropServices;

namespace CommonUtils.Helpers;

public sealed class NaturalStringComparer : IComparer<string>
{
    private static readonly NaturalStringComparer _instance = new();
    public static NaturalStringComparer Instance => _instance;

    private NaturalStringComparer()
    {
    }

    public int Compare(string? x, string? y)
    {
        if (x is null)
        {
            return y is null ? 0 : -1;
        }

        if (y is null)
        {
            return 1;
        }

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
