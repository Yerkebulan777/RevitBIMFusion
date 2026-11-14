namespace DrawingExportModule.Models;

/// <summary>Параметр для ФОП. Колонки VISIBLE/DESCRIPTION/USERMODIFIABLE/HIDEWHENNOVALUE
/// не варьируются — константы пишет <see cref="DrawingExportModule.Services.FopSerializer"/>.</summary>
internal sealed record SharedParameterDefinition(
    Guid Guid,
    string Name,
    string DataType,
    string DataCategory,
    string GroupName);
