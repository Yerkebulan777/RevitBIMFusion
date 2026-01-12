namespace CommonUtils.Compatibility
{
    /// <summary>
    /// Extension методы для проверки аргументов.
    /// </summary>
    public static class GuardExtensions
    {
        /// <summary>
        /// Выбрасывает ArgumentNullException, если аргумент равен null.
        /// </summary>
        public static void ThrowIfNull<T>(this T? argument, string? paramName = null) where T : class
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }
    }
}
