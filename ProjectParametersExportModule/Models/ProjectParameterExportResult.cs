namespace ProjectParametersExportModule.Models;

/// <summary>Содержит результат экспорта общих параметров проекта.</summary>
public sealed record ProjectParameterExportResult(int ExportedCount, string FilePath);
