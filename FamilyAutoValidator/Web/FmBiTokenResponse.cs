using Newtonsoft.Json;

namespace FamilyAutoValidator.Web;

/// <summary>Ответ CreateUserInternal (порт BimTokenDto).</summary>
public sealed class FmBiTokenResponse
{
    [JsonProperty("AccessToken")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonProperty("IsBlocked")]
    public bool IsBlocked { get; set; }
}
