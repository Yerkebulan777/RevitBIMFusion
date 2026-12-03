using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Типоразмер в запросе и в ответе сервера (порт TypesMetaDto; имена свойств — часть контракта JSON).</summary>
public sealed class FmTypeSize
{
    [JsonProperty("Name")]
    public string? Name { get; set; }

    [JsonProperty("Status")]
    public int Status { get; set; }

    [JsonProperty("StatusError")]
    public string? StatusError { get; set; }

    [JsonProperty("TypeGuid")]
    public Guid? TypeGuid { get; set; }

    [JsonProperty("TypeVersion")]
    public int? TypeVersion { get; set; }

    [JsonProperty("InstanceCount")]
    public int InstanceCount { get; set; }

    [JsonProperty("status_of_class_and_city")]
    public string? StatusOfClassAndCity { get; set; }

    [JsonProperty("ParamsList")]
    public List<FmParameter>? ParamsList { get; set; }

    [JsonProperty("comment_designer")]
    public string? CommentDesigner { get; set; }

    [JsonProperty("must_update_status")]
    public int? MustUpdateStatus { get; set; }

    [JsonIgnore]
    internal IReadOnlyList<(int Code, int? MustUpdateStatus)>? ValidationStatuses { get; set; }
}
