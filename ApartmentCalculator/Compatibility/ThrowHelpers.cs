using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace ApartmentCalculator.Compatibility;

/// <summary>
/// Polyfill для ArgumentNullException.ThrowIfNull() для всех версий .NET.
/// В .NET 6+ проксирует вызов к встроенному методу, в .NET Framework 4.8 использует собственную реализацию.
/// </summary>
public static class Guard
{
#if REVIT2023 || REVIT2024
    /// <summary>
    /// Выбрасывает <see cref="ArgumentNullException"/>, если argument равен null.
    /// Полифилл для .NET Framework 4.8.
    /// </summary>
    /// <param name="argument">Аргумент для проверки на null.</param>
    /// <param name="paramName">Имя параметра (автоматически определяется компилятором).</param>
    /// <exception cref="ArgumentNullException">Выбрасывается, если argument равен null.</exception>
    public static void ThrowIfNull([NotNull] object? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
    {
        if (argument is null)
        {
            throw new ArgumentNullException(paramName);
        }
    }
#else
    /// <summary>
    /// Проксирует вызов к встроенному ArgumentNullException.ThrowIfNull() в .NET 8+.
    /// </summary>
    /// <param name="argument">Аргумент для проверки на null.</param>
    /// <param name="paramName">Имя параметра (автоматически определяется компилятором).</param>
    /// <exception cref="ArgumentNullException">Выбрасывается, если argument равен null.</exception>
    public static void ThrowIfNull(
        [NotNull] object? argument,
        [CallerArgumentExpression(nameof(argument))] string? paramName = null)
    {
        ArgumentNullException.ThrowIfNull(argument, paramName);
    }
#endif
}
