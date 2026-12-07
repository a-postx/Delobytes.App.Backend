using System.Net;
using System.Text;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;

public class OzonApiKeyValidator : IApiKeyValidator
{
    private readonly HttpClient _httpClient;

    public OzonApiKeyValidator(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ApiKeyValidationResult> ValidateAsync(
        string apiKey,
        string? apiSecret,
        Dictionary<string, string>? settings,
        CancellationToken ct)
    {
        if (settings == null || !settings.TryGetValue("sellerId", out string? sellerId))
        {
            return ApiKeyValidationResult.Failure("Для Ozon необходимо указать Client ID.");
        }

        using HttpRequestMessage request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://api-seller.ozon.ru/v3/product/list");

        request.Headers.TryAddWithoutValidation("Client-Id", sellerId);
        request.Headers.TryAddWithoutValidation("Api-Key", apiKey);
        request.Content = new StringContent("{ \"filter\": { \"visibility\": \"ALL\" }, \"last_id\": \"\", \"limit\": 1 }", Encoding.UTF8, "application/json");

        try
        {
            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return ApiKeyValidationResult.Success();
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.NotFound)
            {
                // Ozon answers all three for a pair it does not accept, and the pair is exactly what
                // the user may have mixed up: a valid key from another cabinet looks identical here.
                return ApiKeyValidationResult.Failure(
                    "Ozon не принял ключ с этим Client ID. Проверьте, что ключ выпущен для этого кабинета, "
                    + "или укажите Client ID другого кабинета.");
            }

            return ApiKeyValidationResult.Failure(
                $"Ozon вернул неожиданный ответ: {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ApiKeyValidationResult.Failure(
                "Не удалось подключиться к Ozon. Попробуйте позже.");
        }
    }
}
