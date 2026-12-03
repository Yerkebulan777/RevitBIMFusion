using Newtonsoft.Json;

namespace FamilyAutoValidator.Web;

/// <summary>Тело запроса GetKcToken (порт LoginPayloadDto).</summary>
public sealed class FmLoginPayload
{
    [JsonProperty("Email")]
    public string Email { get; set; } = string.Empty;

    [JsonProperty("Password")]
    public string Password { get; set; } = string.Empty;

    [JsonProperty("RequestFromPlugin")]
    public bool RequestFromPlugin { get; set; } = true;
}
