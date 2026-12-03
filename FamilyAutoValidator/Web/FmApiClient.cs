using FamilyAutoValidator.Core;
using Newtonsoft.Json;

namespace FamilyAutoValidator.Web;

/// <summary>Запросы к серверу Family Manager: список проектов, ПЧ и сама проверка (порт WebProjects и WebCheckerModel.SendRequest).</summary>
public static class FmApiClient
{
    public static List<FmProject> GetProjects(FmTokenState tokens)
    {
        return GetList<FmProject>(tokens, FmEndpoints.GetProjectsFilters, "Ошибка при загрузке проектов");
    }

    public static List<int> GetPackageNumbers(FmTokenState tokens)
    {
        return [.. GetList<int?>(tokens, FmEndpoints.PackageNumber, "Ошибка при загрузке ПЧ").OfType<int>()];
    }

    /// <summary>Отправка модели на проверку; возвращает данные ответа со статусами (порт Check/SendRequest/ParseSuccessResponse).</summary>
    public static FmValidationRequest Validate(FmTokenState tokens, FmValidationRequest request)
    {
        string body = FmHttp.PostJson(FmEndpoints.ProjectValidation, request, accessToken: tokens.AccessToken);
        FmValidationResponse? response;
        try
        {
            response = JsonConvert.DeserializeObject<FmValidationResponse>(body, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
            });
        }
        catch (JsonException ex)
        {
            throw new FamilyValidationException($"Ответ не разобран как JSON: {ex.Message}");
        }

        if (response is null || !response.Status || response.Data?.Families is null)
        {
            throw new FamilyValidationException(FmHttp.ReadErrorMessage(body));
        }

        return response.Data;
    }

    private static List<T> GetList<T>(FmTokenState tokens, string url, string errorPrefix)
    {
        string body = FmHttp.GetJson(url, tokens.AccessToken);
        if (string.IsNullOrEmpty(body))
        {
            throw new FamilyValidationException($"{errorPrefix}: сервер вернул пустой ответ.");
        }

        try
        {
            return JsonConvert.DeserializeObject<List<T>>(body) ?? throw new FamilyValidationException($"{errorPrefix}: пустой ответ сервера.");
        }
        catch (JsonException ex)
        {
            throw new FamilyValidationException($"{errorPrefix}: сервер вернул не JSON — {ex.Message}");
        }
    }
}
