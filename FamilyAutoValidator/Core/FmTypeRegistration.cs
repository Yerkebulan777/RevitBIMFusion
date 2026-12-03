using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Регистрационные данные типоразмера из хранилища семейства (порт TypeInfoCoreDto; имена свойств — часть контракта JSON).</summary>
public sealed class FmTypeRegistration
{
    [JsonProperty("id")]
    public int? Id { get; set; }

    [JsonProperty("name")]
    public string? Name { get; set; }

    [JsonProperty("version")]
    public int? Version { get; set; }

    [JsonProperty("case_id")]
    public int? CaseId { get; set; }

    [JsonProperty("guid")]
    public Guid? Guid { get; set; }

    [JsonProperty("house_class")]
    public List<string>? HouseClass { get; set; }
}
