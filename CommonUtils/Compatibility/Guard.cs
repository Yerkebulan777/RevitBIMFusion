using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace CommonUtils.Compatibility
{
    public static class Guard
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfNull<T>([NotNull] T? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfNullOrEmpty([NotNull] string? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            ThrowIfNull(argument, paramName);

            if (argument.Length == 0)
            {
                throw new ArgumentException("Value cannot be null or empty.", paramName);
            }
        }

        internal static void ThrowIfNullOrWhiteSpace(string directoryPath)
        {
            throw new NotImplementedException();
        }
    }
}
