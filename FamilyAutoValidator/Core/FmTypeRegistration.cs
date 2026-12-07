using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Регистрационные данные типоразмера из хранилища семейства (порт TypeInfoCoreDto; имена свойств — часть контракта JSON).</summary>
public sealed class FmTypeRegistration
{
    [JsonProperty("name")]
    public string? Name { get; set; }

    [JsonProperty("version")]
    public int? Version { get; set; }

    [JsonProperty("guid")]
    public Guid? Guid { get; set; }
}
