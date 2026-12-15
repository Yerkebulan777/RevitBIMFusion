using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CommonUtils.FileSystem;

namespace FamilyAutoValidator.Core;

/// <summary>Логин и защищённый Windows пароль Family Manager в отдельном файле профиля пользователя.</summary>
public static class CredentialStore
{
    private const string TargetName = "RevitBIMFusion.FamilyAutoValidator";
    private const uint GenericCredentialType = 1;
    private const string RootName = "FamilyManagerCredentials";

    // Tests redirect this to a temp file so they never touch the real saved login.
    internal static string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RevitBIMFusion",
        "Settings",
        "FamilyManagerCredentials.xml");

    public static void Save(string login, string password)
    {
        WriteXml(login, password, replaceExisting: true);
    }

    public static bool TryGet(out string login, out string password)
    {
        login = string.Empty;
        password = string.Empty;
        try
        {
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using XmlReader reader = XmlReader.Create(stream);
            XElement? root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
            string? storedLogin = root?.Element("Login")?.Value;
            string? protectedPassword = root?.Element("ProtectedPassword")?.Value;
            if (root?.Name != RootName || storedLogin is null || string.IsNullOrWhiteSpace(storedLogin)
                || protectedPassword is not { Length: > 0 })
            {
                return false;
            }

            byte[] passwordBytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedPassword), null, DataProtectionScope.CurrentUser);
            try
            {
                password = Encoding.UTF8.GetString(passwordBytes);
                if (password.Length == 0)
                {
                    return false;
                }

                login = storedLogin;
                return true;
            }
            finally
            {
                Array.Clear(passwordBytes, 0, passwordBytes.Length);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            if (!TryGetLegacy(out login, out password))
            {
                return false;
            }

            try
            {
                WriteXml(login, password, replaceExisting: false);
            }
            catch (Exception migrationError) when (migrationError is IOException or UnauthorizedAccessException or CryptographicException or XmlException or ArgumentException)
            {
                // Сохранённый вход остаётся доступен, если создать XML сейчас не удалось.
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or FormatException or CryptographicException)
        {
            return false;
        }
    }

    public static void Delete()
    {
        _ = CredDelete(TargetName, GenericCredentialType, 0);
        FileCleaner.DeleteExistsFile(FilePath);
    }

    private static void WriteXml(string login, string password, bool replaceExisting)
    {
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] protectedPassword;
        try
        {
            protectedPassword = ProtectedData.Protect(passwordBytes, null, DataProtectionScope.CurrentUser);
        }
        finally
        {
            Array.Clear(passwordBytes, 0, passwordBytes.Length);
        }

        var xml = new XElement(RootName,
            new XElement("Login", login),
            new XElement("ProtectedPassword", Convert.ToBase64String(protectedPassword)));
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tempPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            xml.Save(tempPath);
            if (replaceExisting)
            {
                FileCleaner.MoveOver(tempPath, FilePath);
            }
            else
            {
                File.Move(tempPath, FilePath);
            }
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tempPath);
        }
    }

    private static bool TryGetLegacy(out string login, out string password)
    {
        login = string.Empty;
        password = string.Empty;
        if (!CredRead(TargetName, GenericCredentialType, 0, out IntPtr credentialPtr))
        {
            return false;
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(credentialPtr);
            if (string.IsNullOrWhiteSpace(credential.UserName) || credential.CredentialBlobSize == 0)
            {
                return false;
            }

            string? storedPassword = Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / sizeof(char));
            if (storedPassword is null)
            {
                return false;
            }

            // Старый формат мог сохранять завершающий ноль и лишние байты после пароля.
            int terminator = storedPassword.IndexOf('\0');
            string legacyPassword = terminator >= 0 ? storedPassword[..terminator] : storedPassword;
            if (legacyPassword.Length == 0)
            {
                return false;
            }

            login = credential.UserName;
            password = legacyPassword;
            return true;
        }
        finally
        {
            CredFree(credentialPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, int flags, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, int flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);
}
