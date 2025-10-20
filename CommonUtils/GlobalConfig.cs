using System.Diagnostics;

namespace CommonUtils
{
    public static class GlobalConfig
    {
        public static bool IsDebugMode { get; set; }

        [Conditional("DEBUG")]
        public static void InitializeDebugMode()
        {
            Debug.WriteLine("Debug mode is enabled.");
            IsDebugMode = true;
        }



    }
}
