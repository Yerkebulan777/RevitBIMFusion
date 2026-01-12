using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace CommonUtils.Compatibility
{
    /// <summary>
    /// Polyfill для ArgumentNullException.ThrowIfNull() для всех версий .NET.
    /// Использование: Guard.ThrowIfNull(argument);
    /// </summary>
    public static class Guard
    {
        /// <summary>
        /// Выбрасывает <see cref="ArgumentNullException"/>, если argument равен null.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfNull([NotNull] object? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
#if REVIT2023 || REVIT2024
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }
#else
            ArgumentNullException.ThrowIfNull(argument, paramName);
#endif
        }
    }
}
