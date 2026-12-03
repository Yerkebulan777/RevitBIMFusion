using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Параметр типоразмера в запросе валидации (порт ParameterMeta; имена свойств — часть контракта JSON).</summary>
public sealed class FmParameter
{
    [JsonProperty("Name")]
    public string? Name { get; set; }

    [JsonProperty("TypeOrInst")]
    public bool TypeOrInst { get; set; }

    [JsonProperty("ParameterValue")]
    public string? ParameterValue { get; set; }
}
