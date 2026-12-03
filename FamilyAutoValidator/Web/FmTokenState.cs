using FamilyAutoValidator.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FamilyAutoValidator.Web;

/// <summary>Токены BI Design в памяти процесса с проверкой срока по полю exp (порт AuthToken).</summary>
public sealed class FmTokenState
{
    public string KcToken { get; private set; } = string.Empty;

    public string AccessToken { get; private set; } = string.Empty;

    public bool IsValid => !string.IsNullOrEmpty(KcToken) && !string.IsNullOrEmpty(AccessToken)
        && !IsExpired(KcToken) && !IsExpired(AccessToken);

    public void Update(string kcToken, string accessToken)
    {
        KcToken = kcToken;
        AccessToken = accessToken;
    }

    private static bool IsExpired(string token)
    {
        string[] parts = token.Split('.');
        if (parts.Length < 2)
        {
            return true;
        }

        try
        {
            string json = DecodeBase64Url(parts[1]);
            long? exp = JObject.Parse(json).Value<long?>("exp");
            return exp is null || DateTimeOffset.FromUnixTimeSeconds(exp.Value).UtcDateTime < DateTime.UtcNow;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentOutOfRangeException)
        {
            return true;
        }
    }

    private static string DecodeBase64Url(string segment)
    {
        string padded = segment.Replace('-', '+').Replace('_', '/');
        int remainder = padded.Length % 4;
        if (remainder != 0)
        {
            padded += new string('=', 4 - remainder);
        }

        return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }
}
