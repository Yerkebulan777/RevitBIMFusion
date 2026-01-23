using Microsoft.Win32;
using System.Security;

namespace CommonUtils
{
    public static class RegistryHelper
    {
        private static readonly string[] AllowedPaths = { @"SOFTWARE\RevitBoost" };

        /// <summary>
        /// Проверяет существование раздела реестра. Бросает SecurityException, если путь запрещён.
        /// </summary>
        public static bool IsKeyExists(string path)
        {
            if (!IsPathAllowed(path))
            {
                throw new SecurityException("Registry path not allowed");
            }
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(path);
            return key != null;
        }

        private static bool IsPathAllowed(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            string normalizedPath = path.Replace('/', '\\').Trim();
            if (normalizedPath.Contains("..") || normalizedPath.Contains(":\\"))
            {
                return false;
            }
            foreach (string allowedPath in AllowedPaths)
            {
                if (normalizedPath.StartsWith(allowedPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }



        public static void SetValue(string registryPath, string valueName, object value)
        {
            if (IsPathAllowed(registryPath))
            {
                using RegistryKey? key = Registry.CurrentUser.CreateSubKey(registryPath);
                key?.SetValue(valueName, value);
            }
        }


        public static void DeleteRegistryValues(string path)
        {
            if (!IsPathAllowed(path))
            {
                throw new SecurityException("Registry path not allowed");
            }

            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(path, true);
            if (key != null)
            {
                foreach (string valueName in key.GetValueNames())
                {
                    key.DeleteValue(valueName);
                }
            }
        }
    }
}



