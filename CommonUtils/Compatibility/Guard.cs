
namespace CommonUtils.Compatibility
{
    public static class GuardExtensions
    {
        /// <summary>
        /// Выбрасывает ArgumentNullException, если аргумент равен null.
        /// </summary>
        public static T ThrowIfNull<T>(this T? argument, string? paramName = null) where T : class
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }
            return argument;
        }
    }
}
