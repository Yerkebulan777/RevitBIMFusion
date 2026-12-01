using CommonUtils.FileSystem;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace ClashWorksModule.Core;

internal sealed class ClashHistory
{
    private readonly string _path;

    public ClashHistory(string reportPath, string directory)
    {
        string reportKey = Path.GetFullPath(reportPath).ToUpperInvariant();
        using var hashAlgorithm = SHA256.Create();
        byte[] hash = hashAlgorithm.ComputeHash(Encoding.UTF8.GetBytes(reportKey));
        string fileName = BitConverter.ToString(hash).Replace("-", "") + ".json";
        _path = Path.Combine(directory, fileName);
    }

    public HashSet<string> Read()
    {
        if (!File.Exists(_path))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var serializer = new DataContractJsonSerializer(typeof(string[]));
        string[] keys = serializer.ReadObject(file) as string[] ?? [];
        return new HashSet<string>(keys, StringComparer.Ordinal);
    }

    public bool TryRead(out HashSet<string> keys, out Exception? error)
    {
        try
        {
            keys = Read();
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SerializationException or XmlException)
        {
            keys = new HashSet<string>(StringComparer.Ordinal);
            error = ex;
            return false;
        }
    }

    public void MarkResolved(string key)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using var writeLock = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        HashSet<string> keys = Read();
        if (!keys.Add(key))
        {
            return;
        }

        string tempPath = _path + ".tmp";
        try
        {
            var serializer = new DataContractJsonSerializer(typeof(string[]));
            using (FileStream file = File.Create(tempPath))
            {
                serializer.WriteObject(file, keys.ToArray());
            }
            FileCleaner.MoveOver(tempPath, _path);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tempPath);
        }
    }

    public static string GetKey(ClashTest test, ClashIssue issue) => string.Join("\u001f",
        test.Name, issue.Group, issue.Name,
        issue.FirstElement?.Id.ToString(CultureInfo.InvariantCulture), issue.FirstElement?.SourceModel,
        issue.SecondElement?.Id.ToString(CultureInfo.InvariantCulture), issue.SecondElement?.SourceModel);
}
