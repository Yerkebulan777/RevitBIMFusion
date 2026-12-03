using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Проект BI Design из списка GetProjectsFilters (порт ProjectDataDto; имена свойств — часть контракта JSON).</summary>
public sealed class FmProject
{
    [JsonProperty("ProjectId")]
    public Guid ProjectId { get; set; }

    [JsonProperty("ProjectName")]
    public string ProjectName { get; set; } = string.Empty;

    [JsonProperty("Code")]
    public int Code { get; set; }

    [JsonProperty("BuildingClass")]
    public string? BuildingClass { get; set; }

    [JsonProperty("BuildingClassId")]
    public Guid BuildingClassId { get; set; }

    [JsonProperty("City")]
    public string? City { get; set; }

    [JsonProperty("CityId")]
    public Guid CityId { get; set; }

    [JsonProperty("BIM")]
    public bool Bim { get; set; }
}
