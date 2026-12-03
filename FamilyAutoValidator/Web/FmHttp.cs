using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using FamilyAutoValidator.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FamilyAutoValidator.Web;

/// <summary>Один общий HttpClient всех запросов Family Manager (заголовки User-Agent и Authorization — на каждый запрос).</summary>
internal static class FmHttp
{
    private static readonly HttpClient Client = CreateClient();

    public static string PostJson(string url, object payload, string? accessToken = null, string? headerName = null, string? headerValue = null)
    {
        string json = JsonConvert.SerializeObject(payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (headerName is not null)
        {
            request.Headers.TryAddWithoutValidation(headerName, headerValue);
        }

        using HttpResponseMessage response = Send(request);
        string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            throw new FamilyValidationException($"{(int)response.StatusCode} {response.StatusCode}\n{ExtractErrorMessage(body)}");
        }

        return body;
    }

    public static string GetJson(string url, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage response = Send(request);
        string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            throw new FamilyValidationException($"{(int)response.StatusCode} {response.StatusCode}\n{ExtractErrorMessage(body)}");
        }

        return body;
    }

    /// <summary>Ответ сервера на проверку: десериализация и обработка «сервер вернул не JSON» (порт ParseSuccessResponse).</summary>
    public static string ReadErrorMessage(string body) => ExtractErrorMessage(body);

    private static HttpResponseMessage Send(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd(FmEndpoints.UserAgent);
        return Client.SendAsync(request, HttpCompletionOption.ResponseContentRead).GetAwaiter().GetResult();
    }

    private static HttpClient CreateClient()
    {
        EnsureSecurityProtocol();
        // 100 c — крупная модель на tovalidate (у WebClient плагина таймаут по умолчанию такой же).
        return new HttpClient { Timeout = TimeSpan.FromSeconds(100) };
    }

    private static void EnsureSecurityProtocol()
    {
#if NETFRAMEWORK
        // Revit 2023 (.NET Framework 4.8): TLS 1.2 включается явно, как в плагине (Internet.EnsureSecurityProtocol).
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
    }

    /// <summary>Текст ошибки из ответа сервера: message/Message/title либо усечённое тело (порт ExtractErrorMessage).</summary>
    private static string ExtractErrorMessage(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return "Пустой ответ сервера.";
        }

        string json = responseBody.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (json.StartsWith("<", StringComparison.Ordinal))
        {
            return Truncate(json, 400);
        }

        if (json.StartsWith("{", StringComparison.Ordinal) || json.StartsWith("[", StringComparison.Ordinal))
        {
            try
            {
                JToken token = JToken.Parse(json);
                string? message = token.Value<string>("message") ?? token.Value<string>("Message") ?? token.Value<string>("title");
                if (message is not null && !string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }
            catch (JsonException)
            {
                // Не JSON — покажем усечённое тело ниже.
            }
        }

        return Truncate(json, 400);
    }

    private static string Truncate(string value, int max)
    {
        return string.IsNullOrEmpty(value) || value.Length <= max ? value : value.Substring(0, max) + "...";
    }
}
