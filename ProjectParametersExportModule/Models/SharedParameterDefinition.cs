namespace ProjectParametersExportModule.Models;

internal sealed record SharedParameterDefinition(
    Guid Guid,
    string Name,
    string DataType,
    string DataCategory,
    string GroupName,
    bool Visible,
    string Description,
    bool UserModifiable,
    bool HideWhenNoValue);
