using Newtonsoft.Json;

namespace FamilyAutoValidator.Web;

/// <summary>Ответ GetKcToken (порт AuthTokenDto).</summary>
public sealed class FmKcTokenResponse
{
    [JsonProperty("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonProperty("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;
}
