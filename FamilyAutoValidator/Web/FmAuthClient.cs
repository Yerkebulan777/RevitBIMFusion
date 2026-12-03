using FamilyAutoValidator.Core;
using Newtonsoft.Json;

namespace FamilyAutoValidator.Web;

/// <summary>Вход на сервер Family Manager теми же двумя запросами, что и окно входа плагина (порт AuthPage.Start_Click).</summary>
public static class FmAuthClient
{
    public static void Login(string email, string password, FmTokenState tokens)
    {
        string kcBody = FmHttp.PostJson(FmEndpoints.GetKcToken, new FmLoginPayload { Email = email, Password = password, RequestFromPlugin = true });
        FmKcTokenResponse kc = Deserialize<FmKcTokenResponse>(kcBody, "GetKcToken");

        FmBiTokenResponse bi = Deserialize<FmBiTokenResponse>(
            FmHttp.PostJson(FmEndpoints.CreateUserInternal, new FmBrowserData(), headerName: "KCAccessToken", headerValue: kc.AccessToken),
            "CreateUserInternal");

        if (string.IsNullOrEmpty(bi.AccessToken))
        {
            throw new FamilyValidationException("BI Design не вернул токен доступа.");
        }

        tokens.Update(kc.AccessToken, bi.AccessToken);
    }

    private static T Deserialize<T>(string body, string step) where T : class
    {
        try
        {
            return JsonConvert.DeserializeObject<T>(body) ?? throw new FamilyValidationException($"{step}: пустой ответ сервера.");
        }
        catch (JsonException ex)
        {
            throw new FamilyValidationException($"{step}: сервер вернул не JSON — {ex.Message}");
        }
    }
}
