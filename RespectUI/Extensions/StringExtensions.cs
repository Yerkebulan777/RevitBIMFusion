#if !NETCOREAPP
namespace RespectUI.Extensions;

internal static class StringExtensions
{
    /// <summary>
    ///     Returns a value indicating whether a specified substring occurs within this string.
    /// </summary>
    /// <param name="source">Source string</param>
    /// <param name="value">The string to seek</param>
    /// <param name="comparison">One of the enumeration values that specifies the rules for the search</param>
    /// <returns>True if the value parameter occurs within this string, or if value is the empty string (""); otherwise, false</returns>
    public static bool Contains(this string? source, string? value, StringComparison comparison)
    {
        return source is not null && value is not null && source.IndexOf(value, comparison) >= 0;
    }
}
#endif

