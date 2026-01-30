using System;

namespace CommonUtils.Guards
{
    /// <summary>
    /// Polyfills for ArgumentNullException.ThrowIfNull* and ArgumentException.ThrowIfNull* APIs.
    /// Intended for net48 compatibility.
    /// </summary>
    public static class ArgumentNullException
    {
        public static void ThrowIfNull(object? argument, string? paramName = null)
        {
            if (argument is null)
            {
                throw new System.ArgumentNullException(paramName);
            }
        }
    }

    public static class ArgumentException
    {
        public static void ThrowIfNullOrEmpty(string? argument, string? paramName = null)
        {
            if (string.IsNullOrEmpty(argument))
            {
                throw new System.ArgumentException("Value cannot be null or empty.", paramName);
            }
        }

        public static void ThrowIfNullOrWhiteSpace(string? argument, string? paramName = null)
        {
            if (string.IsNullOrWhiteSpace(argument))
            {
                throw new System.ArgumentException("Value cannot be null or whitespace.", paramName);
            }
        }
    }
}
