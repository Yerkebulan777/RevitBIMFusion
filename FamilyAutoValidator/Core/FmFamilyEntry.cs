using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Семейство или системный типоразмер, собранный из модели, плюс результат проверки (порт FamilyWrapper без WPF-части).</summary>
public sealed class FmFamilyEntry
{
    private bool? _reportedIsTypeSize;

    [JsonProperty("family_name")]
    public string FamilyName { get; set; } = string.Empty;

    [JsonProperty("revitCategoryName")]
    public string RevitCategoryName { get; set; } = string.Empty;

    /// <summary>Регистрационный номер из хранилища семейства; после ответа — из ответа сервера.</summary>
    [JsonProperty("guid")]
    public Guid RegNumber { get; set; }

    [JsonProperty("version")]
    public int Version { get; set; }

    /// <summary>Версия семейства в базе из ответа сервера.</summary>
    [JsonProperty("current_version")]
    public int CurrentVersion { get; set; }

    [JsonProperty("isTypeSize")]
    public bool IsTypeSize
    {
        get => _reportedIsTypeSize.GetValueOrDefault();
        set => _reportedIsTypeSize = value;
    }

    [JsonIgnore]
    internal bool? ReportedIsTypeSize => _reportedIsTypeSize;

    [JsonProperty("TypesInfo")]
    public List<FmTypeSize> Types { get; set; } = [];

    /// <summary>Количество размещённых элементов (для системного типа — экземпляров). В запрос не уходит.</summary>
    [JsonIgnore]
    public int CountOfElement { get; set; }

    /// <summary>Регистрационные данные типоразмеров из хранилища семейства. В запрос не уходит.</summary>
    [JsonIgnore]
    public string? TypeData { get; set; }

    // Результат проверки.
    [JsonProperty("url")]
    public string? Url { get; set; }

    [JsonProperty("wikiUrl")]
    public string? WikiUrl { get; set; }

    [JsonProperty("remark")]
    public string? Remark { get; set; }

    [JsonProperty("status_list")]
    public string? StatusList { get; set; }

    /// <summary>Статус семейства: NOT_REGISTERED при любом ошибочном типоразмере, иначе REGISTERED_AND_RELEVANT. В запрос не уходит.</summary>
    [JsonIgnore]
    public int Status { get; set; }
}
