using Newtonsoft.Json;

namespace FamilyAutoValidator.Web;

/// <summary>Тело запроса CreateUserInternal (порт BrowserDataDto).</summary>
public sealed class FmBrowserData
{
    [JsonProperty("Description")]
    public string Description { get; set; } = "Плагин PriceCheck BI-BIM-Tools";

    [JsonProperty("Name")]
    public string Name { get; set; } = "PriceCheck Plugin";

    [JsonProperty("Ua")]
    public string Ua { get; set; } = string.Empty;

    [JsonProperty("Version")]
    public string Version { get; set; } = "1.0";
}
