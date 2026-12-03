namespace FamilyAutoValidator.Core;

/// <summary>Параметры пакетной проверки папки.</summary>
public sealed record FmBatchOptions(string Folder, int PackageNumber, string LogPath, Action<string, int, int> Progress);
