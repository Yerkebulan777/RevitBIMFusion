using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CommonUtils.UI
{
    public static class WindowFocusManager
    {
        /// <summary>
        /// Активирует главное окно процесса Revit.
        /// </summary>
        public static bool SetActivateWindow()
        {
            IntPtr ptr = GetActivateWindow();
            return ptr != IntPtr.Zero && SetForegroundWindow(ptr);
        }

        /// <summary>
        /// Возвращает дескриптор активного окна текущего процесса.
        /// </summary>
        public static IntPtr GetActivateWindow()
        {
            Process process = Process.GetCurrentProcess();
            return process.MainWindowHandle;
        }

        /// <summary>
        /// Устанавливает владельца окна, чтобы форма отображалась поверх Revit.
        /// </summary>
        public static void SetOwnerWindow(this Window window)
        {
            _ = new WindowInteropHelper(window)
            {
                Owner = GetActivateWindow()
            };
        }


        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);


        [DllImport("Kernel32")]
        private static extern bool CloseHandle(IntPtr handle);

    }
}


