using Newtonsoft.Json;

namespace FamilyAutoValidator.Core;

/// <summary>Ответ сервера на валидацию (порт ResponseData; данные повторяют структуру запроса со статусами).</summary>
public sealed class FmValidationResponse
{
    [JsonProperty("status")]
    public bool Status { get; set; }

    [JsonProperty("data")]
    public FmValidationRequest? Data { get; set; }
}
