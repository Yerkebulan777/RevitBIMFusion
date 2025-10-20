namespace CommonUtils.Logger
{
    public static class LoggerFactory
    {
        /// <summary>
        /// Создает логгер для конкретного типа 
        /// </summary>
        public static IModuleLogger CreateLogger<T>(string? revitFilePath = null)
        {
            return ModuleLogger.Create<T>(revitFilePath);
        }
    }


}