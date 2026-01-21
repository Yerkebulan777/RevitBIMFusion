using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;

namespace AIManager.Security
{
    public class SecureStorage
    {
        private const string RegistryKeyPath = @"Software\RevitBoost\Security";
        private const string EntropyValueName = "Entropy";
        private static readonly Lazy<byte[]> Entropy = new(GetOrCreateEntropy);

        private static byte[] GetOrCreateEntropy()
        {
            try
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false);
                if (key?.GetValue(EntropyValueName) is byte[] existingEntropy && existingEntropy.Length == 32)
                {
                    return existingEntropy;
                }
            }
            catch
            {
                // Если не удалось прочитать, создадим новую
            }

            // Создаём новую криптографически стойкую энтропию
            byte[] newEntropy = new byte[32];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(newEntropy);
            }

            // Сохраняем в реестр
            try
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath);
                key?.SetValue(EntropyValueName, newEntropy, RegistryValueKind.Binary);
            }
            catch
            {
                // Если не удалось сохранить, используем текущую энтропию (не идеально, но лучше чем 1,2,3...)
            }

            return newEntropy;
        }

        public string EncryptValue(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
            {
                return plainText;
            }

            // ProtectData is only available on Windows.
            // .NET 8 might need platform check, but this is a Revit Addin (Windows only)
            
            byte[] data = Encoding.Unicode.GetBytes(plainText);
            byte[] encryptedData = ProtectedData.Protect(data, Entropy.Value, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encryptedData);
        }

        public string DecryptValue(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText))
            {
                return cipherText;
            }

            try
            {
                byte[] encryptedData = Convert.FromBase64String(cipherText);
                byte[] data = ProtectedData.Unprotect(encryptedData, Entropy.Value, DataProtectionScope.CurrentUser);
                return Encoding.Unicode.GetString(data);
            }
            catch (CryptographicException ex)
            {
                // Логируем критическую ошибку расшифровки (возможна компрометация данных)
                System.Diagnostics.Debug.WriteLine($"Failed to decrypt value: {ex.Message}");
                // throw new InvalidOperationException("Failed to decrypt API key. The key may be corrupted or tampered with.", ex);
                return string.Empty; // Fail safe
            }
            catch (FormatException ex)
            {
                // Неправильный формат Base64
                System.Diagnostics.Debug.WriteLine($"Invalid Base64 format: {ex.Message}");
                return string.Empty;
            }
        }
    }
}
