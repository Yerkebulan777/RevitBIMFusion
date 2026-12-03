using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace FamilyAutoValidator.Core;

/// <summary>Логин и пароль Family Manager в Диспетчере учётных данных Windows. Пароль не попадает ни в файлы, ни в логи.</summary>
public static class CredentialStore
{
    private const string TargetName = "RevitBIMFusion.FamilyAutoValidator";
    private const uint GenericCredentialType = 1;
    private const uint PersistLocalMachine = 2;

    public static void Save(string login, string password)
    {
        Delete();
        byte[] blob = Encoding.Unicode.GetBytes(password);
        var credential = new Credential
        {
            Type = GenericCredentialType,
            Persist = PersistLocalMachine,
            TargetName = TargetName,
            UserName = login,
            CredentialBlobSize = (uint)(blob.Length * sizeof(char)),
            CredentialBlob = Marshal.StringToHGlobalUni(password),
        };
        try
        {
            if (!CredWrite(ref credential, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось сохранить учётные данные в Диспетчер учётных данных Windows.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(credential.CredentialBlob);
        }
    }

    public static bool TryGet(out string login, out string password)
    {
        login = string.Empty;
        password = string.Empty;
        if (!CredRead(TargetName, GenericCredentialType, 0, out IntPtr credentialPtr))
        {
            return false;
        }

        IntPtr credentialHandle = credentialPtr;
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(credentialHandle);
            login = credential.UserName ?? string.Empty;
            byte[] blob = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
            password = Encoding.Unicode.GetString(blob);
            return true;
        }
        finally
        {
            CredFree(credentialHandle);
        }
    }

    public static void Delete()
    {
        _ = CredDelete(TargetName, GenericCredentialType, 0);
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

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, int flags, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, int flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);
}
