using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Тело запроса на валидацию и одновременно модель ответа сервера (порт RequestData; имена свойств — часть контракта JSON).</summary>
public sealed class FmValidationRequest
{
    [JsonProperty("project")]
    public string? Project { get; set; }

    [JsonProperty("url")]
    public string? ReportUrl { get; set; }

    [JsonProperty("families")]
    public List<FmFamilyEntry>? Families { get; set; }

    [JsonProperty("projectNameBi")]
    public string? ProjectNameBi { get; set; }

    [JsonProperty("code")]
    public int Code { get; set; }

    [JsonProperty("projectId")]
    public Guid ProjectId { get; set; }

    [JsonProperty("cityId")]
    public Guid CityId { get; set; }

    [JsonProperty("buildingClassId")]
    public Guid BuildingClassId { get; set; }

    [JsonProperty("packageNumber")]
    public int PackageNumber { get; set; }

    [JsonProperty("all_families")]
    public List<string>? AllFamilies { get; set; }

    /// <summary>Черновая проверка: официальный отчёт в Design не создаётся.</summary>
    [JsonProperty("saveReport")]
    public bool SaveReport { get; set; } = true;
}
